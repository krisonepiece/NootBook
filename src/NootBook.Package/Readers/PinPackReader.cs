using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json;
using NootBook.Domain.Dialogues;
using NootBook.Domain.Notebooks;
using NootBook.Package.Manifests;
using NootBook.Package.Sqlite;

namespace NootBook.Package.Readers;

/// <summary>Stages and validates a PinPack before exposing its contents.</summary>
public sealed class PinPackReader
{
    private const int MaxEntries = 20_000;
    private const long MaxManifestBytes = 8 * 1024 * 1024;
    private const long MaxEntryBytes = 128 * 1024 * 1024;
    private const long MaxTotalBytes = 2L * 1024 * 1024 * 1024;
    private const long MaxCoverBytes = 20 * 1024 * 1024;
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    /// <summary>Validates an archive and returns a disposable staged import for preview.</summary>
    public async Task<StagedPinPack> OpenAsync(string packagePath, string libraryRoot, CancellationToken cancellationToken = default)
    {
        if (!string.Equals(Path.GetExtension(packagePath), PinPackManifest.FileExtension, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException($"Choose a {PinPackManifest.FileExtension} file.");

        libraryRoot = Path.GetFullPath(libraryRoot);
        var staging = Path.Combine(libraryRoot, $".import-{Guid.NewGuid():N}");
        Directory.CreateDirectory(staging);
        try
        {
            using var archive = await ZipFile.OpenReadAsync(packagePath, cancellationToken);
            var entries = IndexEntries(archive);
            if (!entries.TryGetValue("manifest.json", out var manifestEntry) || manifestEntry.Length > MaxManifestBytes)
                throw new InvalidDataException("The study package does not contain a valid manifest.json.");

            var manifestPath = Path.Combine(staging, "manifest.json");
            await ExtractAsync(manifestEntry, manifestPath, cancellationToken);
            var manifestBytes = await File.ReadAllBytesAsync(manifestPath, cancellationToken);
            var manifest = JsonSerializer.Deserialize<PinPackManifest>(manifestBytes, JsonOptions)
                ?? throw new InvalidDataException("The study package manifest is invalid.");
            File.Delete(manifestPath);

            if (manifest.Format != PinPackManifest.FormatIdentifier || manifest.FormatVersion != 1 ||
                manifest.SchemaVersion is < NotebookDatabase.MinimumPackageSchemaVersion or > NotebookDatabase.SchemaVersion ||
                manifest.Status != "stable" ||
                manifest.ExportMode is not ("text-only" or "with-audio") ||
                manifest.NotebookId == Guid.Empty || string.IsNullOrWhiteSpace(manifest.Title) ||
                manifest.Files is null || manifest.Files.Count != entries.Count - 1)
                throw new InvalidDataException("The study package manifest or version is unsupported.");

            var files = new Dictionary<string, PackageFile>(StringComparer.OrdinalIgnoreCase);
            foreach (var file in manifest.Files)
            {
                if (file is null || string.IsNullOrEmpty(file.Path) || file.Path == "manifest.json" ||
                    !files.TryAdd(file.Path, file) || !entries.TryGetValue(file.Path, out var entry) ||
                    entry.FullName != file.Path || entry.Length != file.SizeBytes)
                    throw new InvalidDataException("The manifest file list does not match the study package contents.");

                var destination = Path.Combine(staging, file.Path);
                var hash = await ExtractAsync(entry, destination, cancellationToken);
                if (!string.Equals(hash, file.Sha256, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException("A study package file hash does not match the manifest.");
            }

            if (!files.ContainsKey("notebook.db"))
                throw new InvalidDataException("The study package does not contain a notebook database.");
            var covers = files.Keys.Where(path => PinPackManifest.CoverNames.Contains(path)).ToArray();
            if (covers.Length > 1 || (manifest.Cover is null ? covers.Length != 0 : covers is not [var cover] || cover != manifest.Cover) ||
                (manifest.Cover is not null && files[manifest.Cover].SizeBytes > MaxCoverBytes))
                throw new InvalidDataException("The study package cover does not match the manifest.");

            var database = Path.Combine(staging, "notebook.db");
            var notebook = await NotebookDatabase.ReadPackageAsync(database, manifest.SchemaVersion, cancellationToken);
            if (notebook.NotebookId != manifest.NotebookId || notebook.Title != manifest.Title ||
                notebook.CreatedAt != manifest.CreatedAt ||
                notebook.Revision != manifest.Revision ||
                notebook.Dialogues.Any(d => d.Id == Guid.Empty) ||
                notebook.Dialogues.Select(d => d.Id).Distinct().Count() != notebook.Dialogues.Count)
                throw new InvalidDataException("The notebook metadata does not match the manifest.");

            var audio = notebook.Dialogues.SelectMany(d => (d.Analysis?.Cards ?? []).Select(c => c.Audio).Prepend(d.Audio))
                .Concat(notebook.PinCards.Select(card => card.Audio))
                .OfType<AudioClip>().ToArray();
            if ((audio.Length == 0) != (manifest.ExportMode == "text-only") ||
                audio.Any(clip => !clip.Path.StartsWith("audio/", StringComparison.Ordinal) ||
                    !files.TryGetValue(clip.Path, out var file) || file.Path != clip.Path ||
                    !string.Equals(file.Sha256, clip.Sha256, StringComparison.OrdinalIgnoreCase)) ||
                audio.Select(clip => clip.Path).Distinct(StringComparer.Ordinal).Count() != files.Count - 1 - covers.Length)
                throw new InvalidDataException("The audio files do not match the references in the notebook.");

            await new SqliteNotebookRepository().SaveAsync(staging, notebook, cancellationToken);
            return new StagedPinPack(staging, libraryRoot, manifest, notebook);
        }
        catch
        {
            Directory.Delete(staging, recursive: true);
            throw;
        }
    }

    private static Dictionary<string, ZipArchiveEntry> IndexEntries(ZipArchive archive)
    {
        if (archive.Entries.Count > MaxEntries)
            throw new InvalidDataException("The study package exceeds the archive entry limit.");

        var entries = new Dictionary<string, ZipArchiveEntry>(StringComparer.OrdinalIgnoreCase);
        long total = 0;
        foreach (var entry in archive.Entries)
        {
            if (!IsAllowedPath(entry.FullName) || !entries.TryAdd(entry.FullName, entry) ||
                entry.Length < 0 || entry.Length > MaxEntryBytes || (total += entry.Length) > MaxTotalBytes ||
                ((entry.ExternalAttributes >> 16) & 0xf000) == 0xa000)
                throw new InvalidDataException("The study package contains an invalid path or a duplicate entry, or it exceeds an extraction limit.");
        }

        return entries;
    }

    private static bool IsAllowedPath(string path)
    {
        if (path is "manifest.json" or "notebook.db" || PinPackManifest.CoverNames.Contains(path))
            return true;

        if (!path.StartsWith("audio/", StringComparison.Ordinal) || path.Length > 160)
            return false;

        var name = path[6..];
        if (name.Contains('/') || name.Contains('\\'))
            return false;
        var stem = Path.GetFileNameWithoutExtension(name);
        return (Path.GetExtension(name) is ".opus" or ".wav" or ".mp3") &&
            stem.Length > 0 && stem.All(c => char.IsAsciiHexDigit(c) || c == '-' || c is 's' or 'p' or 'n');
    }

    private static async Task<string> ExtractAsync(ZipArchiveEntry entry, string destination, CancellationToken cancellationToken)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
        await using var input = await entry.OpenAsync(cancellationToken);
        await using var output = new FileStream(destination, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        var buffer = new byte[64 * 1024];
        long total = 0;
        int read;
        while ((read = await input.ReadAsync(buffer, cancellationToken)) != 0)
        {
            if ((total += read) > entry.Length)
                throw new InvalidDataException("An extracted study package file exceeded its declared size.");
            hash.AppendData(buffer, 0, read);
            await output.WriteAsync(buffer.AsMemory(0, read), cancellationToken);
        }

        if (total != entry.Length)
            throw new InvalidDataException("An extracted study package file does not match its declared size.");
        return Convert.ToHexString(hash.GetHashAndReset());
    }
}

/// <summary>A verified package awaiting confirmation. Disposing an uncommitted import removes staging files.</summary>
public sealed class StagedPinPack : IDisposable
{
    private readonly string staging;
    private readonly string libraryRoot;
    private bool finished;

    internal StagedPinPack(string staging, string libraryRoot, PinPackManifest manifest, Notebook notebook)
    {
        this.staging = staging;
        this.libraryRoot = libraryRoot;
        Manifest = manifest;
        Notebook = notebook;
    }

    /// <summary>Verified package metadata.</summary>
    public PinPackManifest Manifest { get; }

    /// <summary>Verified and migrated teaching content.</summary>
    public Notebook Notebook { get; }

    /// <summary>The packaged cover inside a committed notebook folder, if the package has one.</summary>
    public string? CoverPath(string committedDirectory) =>
        Manifest.Cover is { } cover ? Path.Combine(committedDirectory, cover) : null;

    /// <summary>Moves validated content to a new library folder without replacing an existing notebook.</summary>
    public string Commit()
    {
        ObjectDisposedException.ThrowIf(finished, this);
        var destination = Path.Combine(libraryRoot, $"{Notebook.NotebookId:N}-{Guid.NewGuid():N}");
        Directory.Move(staging, destination);
        finished = true;
        return destination;
    }

    /// <inheritdoc />
    public void Dispose()
    {
        if (!finished)
        {
            Directory.Delete(staging, recursive: true);
            finished = true;
        }
    }
}
