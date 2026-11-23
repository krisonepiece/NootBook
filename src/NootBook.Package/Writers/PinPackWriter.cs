using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using NootBook.Application.Analysis;
using NootBook.Application.Persistence;
using NootBook.Domain.Dialogues;
using NootBook.Domain.Media;
using NootBook.Domain.Notebooks;
using NootBook.Package.Manifests;
using NootBook.Package.Sqlite;

namespace NootBook.Package.Writers;

/// <summary>
/// PinPack export (<c>.pinpack</c>): ZIP with manifest, SQLite notebook and referenced audio.
/// Private work data (checkpoint, learning records, absolute paths) is never included.
/// </summary>
public sealed class PinPackWriter
{
    private static readonly string[] AllowedAudioExtensions = [".opus", ".wav", ".mp3"];

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        IgnoreReadOnlyProperties = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        Converters = { new JsonStringEnumConverter() },
    };

    /// <summary>Builds the package in a staging folder and atomically replaces <paramref name="packagePath"/>.</summary>
    /// <param name="notebook">Notebook to export.</param>
    /// <param name="packagePath">Target <c>.pinpack</c> path. On failure the existing file is kept.</param>
    /// <param name="notebookDirectory">Directory that audio paths are relative to; required when any dialogue has audio.</param>
    /// <param name="cancellationToken">Cancels the export.</param>
    /// <exception cref="InvalidDataException">An audio path escapes the notebook directory or an audio file changed.</exception>
    /// <exception cref="FileNotFoundException">A referenced audio file is missing.</exception>
    public Task WriteAsync(Notebook notebook, string packagePath, string? notebookDirectory = null, CancellationToken cancellationToken = default) =>
        WriteAsync(notebook, packagePath, notebookDirectory, new PinPackExportOptions(), cancellationToken);

    /// <summary>Exports a full or selected notebook snapshot in the requested audio mode.</summary>
    public async Task WriteAsync(Notebook notebook, string packagePath, string? notebookDirectory,
        PinPackExportOptions options, CancellationToken cancellationToken = default)
    {
        var selected = options.DialogueIds?.ToHashSet();
        var selectedCardIds = options.CardIds?.ToHashSet();
        if (selectedCardIds is not null && (selected is not null || options.SourceId is not null || selectedCardIds.Count == 0 ||
            selectedCardIds.Except(notebook.PinCards.Select(card => card.Id).Concat(notebook.Expressions.Select(item => item.Id))).Any()))
        {
            throw new ArgumentException("Select valid study cards from the notebook.", nameof(options));
        }
        var selectedCards = selectedCardIds is null ? [] : notebook.PinCards.Where(card => selectedCardIds.Contains(card.Id)).ToArray();
        if (selectedCardIds is not null)
        {
            var cardSources = selectedCards.SelectMany(card => card.SourceIds)
                .Concat(notebook.Expressions.Where(item => selectedCardIds.Contains(item.Id)).Select(item => item.DialogueId)).ToHashSet();
            selected = notebook.Dialogues.Where(line => cardSources.Contains(line.Id)).Select(line => line.Id).ToHashSet();
            notebook = notebook with { NotebookId = Guid.NewGuid() };
        }
        var sourceScope = options.SourceId is { } sourceId
            ? notebook.Sources.Single(source => source.Id == sourceId) : null;
        if (sourceScope is not null)
        {
            notebook = notebook with
            {
                NotebookId = sourceScope.Id, Title = sourceScope.Title, Media = sourceScope.Media,
                Kind = sourceScope.Kind ?? sourceScope.Media?.Kind ?? MediaKind.Video,
                MediaDetails = sourceScope.MediaDetails,
                ReplacementOriginalCues = [], OriginalSubtitleFileName = null,
                ImportedTranslationCues = [], ImportedTranslationFileName = null,
            };
            selected = sourceScope.DialogueOrigins.Keys.ToHashSet();
        }
        if (selected is not null && ((selected.Count == 0 && sourceScope is null && selectedCardIds is null) || selected.Except(notebook.Dialogues.Select(d => d.Id)).Any()))
            throw new ArgumentException("Select valid dialogue lines from the notebook.", nameof(options));

        var target = Path.GetFullPath(packagePath);
        if (!string.Equals(Path.GetExtension(target), PinPackManifest.FileExtension, StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException($"Use the {PinPackManifest.FileExtension} extension for new study packages.", nameof(packagePath));
        if (notebookDirectory is not null && WorkDirectoryLayout.IsReserved(Path.GetFullPath(notebookDirectory), target))
            throw new ArgumentException("The export path must not overwrite a notebook work file.", nameof(packagePath));
        Directory.CreateDirectory(Path.GetDirectoryName(target)!);
        var staging = Path.Combine(Path.GetTempPath(), $"nootbook-{Guid.NewGuid():N}");
        var temporary = $"{target}.{Guid.NewGuid():N}.tmp";
        Directory.CreateDirectory(staging);
        try
        {
            var dialogues = new List<Dialogue>(notebook.Dialogues.Count);
            for (var index = 0; index < notebook.Dialogues.Count; index++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var dialogue = notebook.Dialogues[index];
                if (selected is not null && !selected.Contains(dialogue.Id))
                    continue;

                if (dialogue.Audio is { } audio)
                {
                    dialogue = dialogue with { Audio = options.IncludeAudio ? CopyAudio(audio, $"{dialogue.Id:N}", notebookDirectory, staging) : null };
                }

                if (dialogue.Analysis is { Cards: { } cards } analysis)
                {
                    var currentCards = new List<LearningCard>(cards.Count);
                    var copied = new Dictionary<AudioClip, AudioClip>();
                    foreach (var card in cards)
                    {
                        if ((selectedCardIds is not null && !selectedCards.Any(item => item.SourceIds.FirstOrDefault() == dialogue.Id &&
                            item.SourceFingerprint is not null && item.SourceFingerprint == card.SourceFingerprint && item.Text == card.Quote)) ||
                            LearningCardSources.Resolve(notebook.Dialogues, index, card) is null ||
                            (selected is not null && notebook.Dialogues.Skip(index).Take(card.FollowingCues + 1).Any(d => !selected.Contains(d.Id))))
                        {
                            continue;
                        }

                        if (!options.IncludeAudio || card.Audio is not { } span)
                        {
                            currentCards.Add(card with { Audio = null });
                            continue;
                        }

                        if (!copied.TryGetValue(span, out var packaged))
                        {
                            packaged = CopyAudio(span, $"{dialogue.Id:N}-span-{copied.Count + 1}", notebookDirectory, staging);
                            copied.Add(span, packaged);
                        }

                        currentCards.Add(card with { Audio = packaged });
                    }

                    dialogue = dialogue.WithAnalysis(analysis with { Cards = currentCards });
                }

                dialogues.Add(dialogue);
            }

            var exportCards = selectedCardIds is not null ? selectedCards : notebook.PinCards.Where(card => selected is null ||
                (card.SourceIds.Count == 0 && sourceScope?.CardIds?.Contains(card.Id) == true) ||
                (card.SourceIds.Count > 0 && card.SourceIds.All(selected.Contains))).ToArray();
            var snapshot = notebook with
            {
                Dialogues = dialogues,
                Expressions = notebook.Expressions.Where(e => selectedCardIds is not null
                    ? selectedCardIds.Contains(e.Id) && !selectedCards.Any(card => card.Id == e.Id)
                    : selected is null || selected.Contains(e.DialogueId)).ToArray(),
                DismissedExpressions = selectedCardIds is not null ? [] : notebook.DismissedExpressions
                    .Where(e => selected is null || selected.Contains(e.DialogueId)).ToArray(),
                DeletedDialogueIds = [],
                ManualDialogueIds = [],
                PinCards = exportCards.Select(card => card with { Audio = options.IncludeAudio && card.Audio is { } clip
                    ? CopyAudio(clip, $"c-{card.Id:N}", notebookDirectory, staging) : null }).ToArray(),
                FinalExplanations = notebook.FinalExplanations.Where(e => dialogues.Any(d => d.Id == e.Key))
                    .ToDictionary(e => e.Key, e => e.Value),
            };
            if (selected is not null)
            {
                var cardIds = snapshot.PinCards.Select(card => card.Id).Concat(snapshot.Expressions.Select(item => item.Id)).ToHashSet();
                var cueIds = dialogues.SelectMany(dialogue => dialogue.TranslationCueSequences).ToHashSet();
                var originalIds = dialogues.SelectMany(dialogue => dialogue.SourceCueSequences).ToHashSet();
                var exportSources = sourceScope is null ? notebook.Sources : [sourceScope];
                var byId = dialogues.ToDictionary(dialogue => dialogue.Id);
                snapshot = snapshot with
                {
                    ReplacementOriginalCues = snapshot.ReplacementOriginalCues.Where(cue => originalIds.Contains(cue.Sequence)).ToArray(),
                    OriginalSubtitleFileName = null,
                    ImportedTranslationCues = snapshot.ImportedTranslationCues.Where(cue => cueIds.Contains(cue.Sequence)).ToArray(),
                    ImportedTranslationFileName = null,
                    Sources = exportSources.Select(source =>
                    {
                        var origins = source.DialogueOrigins.Where(pair => selected.Contains(pair.Key)).ToDictionary();
                        var scoped = origins.Keys.Select(id => byId[id]).ToArray();
                        var scopedOriginal = scoped.SelectMany(dialogue => dialogue.SourceCueSequences).ToHashSet();
                        var scopedTranslation = scoped.SelectMany(dialogue => dialogue.TranslationCueSequences).ToHashSet();
                        return source with
                        {
                            DialogueOrigins = origins,
                            CardIds = (source.CardIds ?? []).Where(cardIds.Contains).ToArray(),
                            ReplacementOriginalCues = source.ReplacementOriginalCues.Where(cue => scopedOriginal.Contains(cue.Sequence)).ToArray(),
                            ImportedTranslationCues = source.ImportedTranslationCues.Where(cue => scopedTranslation.Contains(cue.Sequence)).ToArray(),
                            OriginalSubtitleFileName = null,
                            TranslationSubtitleFileName = null,
                        };
                    }).Where(source => source.DialogueOrigins.Count > 0 || source.CardIds is { Count: > 0 }).ToArray(),
                };
            }
            await NotebookDatabase.CreateAsync(Path.Combine(staging, "notebook.db"), WithoutLocalFiles(snapshot), cancellationToken);
            var cover = CopyCover(options.CoverPath, staging);
            var audioFiles = dialogues.SelectMany(d => (d.Analysis?.Cards ?? []).Select(c => c.Audio).Prepend(d.Audio))
                .Concat(snapshot.PinCards.Select(card => card.Audio))
                .OfType<AudioClip>().Distinct().ToArray();
            var manifest = new PinPackManifest(NotebookDatabase.SchemaVersion, notebook.NotebookId, notebook.Title, notebook.CreatedAt)
            {
                Files = await HashFilesAsync(staging, audioFiles, cancellationToken),
                ExportMode = audioFiles.Length > 0 ? "with-audio" : "text-only",
                Revision = notebook.Revision,
                Source = options.Source,
                RightsStatus = options.RightsStatus,
                Cover = cover,
            };
            await File.WriteAllTextAsync(Path.Combine(staging, "manifest.json"), JsonSerializer.Serialize(manifest, JsonOptions), cancellationToken);

            await ZipFile.CreateFromDirectoryAsync(staging, temporary, CompressionLevel.Optimal, includeBaseDirectory: false, cancellationToken);
            cancellationToken.ThrowIfCancellationRequested();
            File.Move(temporary, target, overwrite: true);
        }
        finally
        {
            if (File.Exists(temporary))
            {
                File.Delete(temporary);
            }

            if (Directory.Exists(staging))
            {
                Directory.Delete(staging, recursive: true);
            }
        }
    }

    /// <summary>
    /// Drops what identifies the exporter's own files: the video fingerprint and subtitle file names.
    /// The subtitles themselves travel in the notebook; importers link their own copy of the video.
    /// </summary>
    private static Notebook WithoutLocalFiles(Notebook notebook) => notebook with
    {
        Media = notebook.Media is { } media ? media with { Sha256 = "" } : null,
        OriginalSubtitleFileName = null,
        ImportedTranslationFileName = null,
        Sources = notebook.Sources.Select(source => source with
        {
            Media = source.Media is { } media ? media with { Sha256 = "" } : null,
            OriginalSubtitleFileName = null,
            TranslationSubtitleFileName = null,
        }).ToArray(),
    };

    private const long MaxCoverBytes = 20 * 1024 * 1024;

    private static string? CopyCover(string? coverPath, string staging)
    {
        if (coverPath is null || !File.Exists(coverPath) || new FileInfo(coverPath).Length > MaxCoverBytes)
            return null;
        var extension = Path.GetExtension(coverPath).ToLowerInvariant() switch
        {
            ".png" => ".png",
            ".jpg" or ".jpeg" => ".jpg",
            ".webp" => ".webp",
            _ => null,
        };
        if (extension is null)
            return null;
        var name = "cover" + extension;
        File.Copy(coverPath, Path.Combine(staging, name));
        return name;
    }

    private static AudioClip CopyAudio(AudioClip audio, string name, string? notebookDirectory, string staging)
    {
        if (notebookDirectory is null || Path.IsPathRooted(audio.Path))
        {
            throw new InvalidDataException("Package audio paths must be relative to a supplied notebook directory.");
        }

        var root = Path.GetFullPath(notebookDirectory) + Path.DirectorySeparatorChar;
        var source = Path.GetFullPath(Path.Combine(root, audio.Path));
        if (!source.StartsWith(root, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidDataException("Audio path escapes notebook directory.");
        }

        if (!File.Exists(source))
        {
            throw new FileNotFoundException("Referenced audio is missing.", source);
        }

        var extension = Path.GetExtension(source).ToLowerInvariant();
        if (!AllowedAudioExtensions.Contains(extension))
        {
            throw new InvalidDataException("Unsupported audio extension.");
        }

        var relative = $"audio/{name}{extension}";
        var destination = Path.Combine(staging, relative);
        Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
        File.Copy(source, destination);
        return audio with { Path = relative };
    }

    private static async Task<IReadOnlyList<PackageFile>> HashFilesAsync(string staging, AudioClip[] audio, CancellationToken cancellationToken)
    {
        var expectedHashes = audio.ToDictionary(clip => clip.Path, clip => clip.Sha256);
        var files = new List<PackageFile>();
        foreach (var file in Directory.EnumerateFiles(staging, "*", SearchOption.AllDirectories).Order(StringComparer.Ordinal))
        {
            await using var stream = File.OpenRead(file);
            var hash = Convert.ToHexString(await SHA256.HashDataAsync(stream, cancellationToken)).ToLowerInvariant();
            var relative = Path.GetRelativePath(staging, file).Replace('\\', '/');
            if (expectedHashes.TryGetValue(relative, out var expected) && !string.Equals(expected, hash, StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidDataException($"Audio {relative} changed after notebook generation.");
            }

            files.Add(new PackageFile(relative, stream.Length, hash));
        }

        return files;
    }
}

/// <summary>Controls the contents and attribution of a PinPack snapshot.</summary>
public sealed record PinPackExportOptions(bool IncludeAudio = true, IReadOnlyCollection<Guid>? DialogueIds = null,
    string RightsStatus = "unknown", string? Source = null, Guid? SourceId = null, IReadOnlyCollection<Guid>? CardIds = null)
{
    /// <summary>Optional local cover image (PNG, JPEG or WebP) shipped as the package cover.</summary>
    public string? CoverPath { get; init; }
}
