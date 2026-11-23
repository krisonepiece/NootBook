namespace NootBook.Package.Manifests;

/// <summary>A packaged file with its size and hash. The manifest never hashes itself.</summary>
/// <param name="Path">Archive-relative path with forward slashes.</param>
/// <param name="SizeBytes">Uncompressed size.</param>
/// <param name="Sha256">Lower-case hex SHA-256.</param>
public sealed record PackageFile(string Path, long SizeBytes, string Sha256);

/// <summary><c>manifest.json</c> of a PinPack (<c>.pinpack</c>).</summary>
/// <param name="SchemaVersion">notebook.db schema version.</param>
/// <param name="NotebookId">Stable notebook identifier.</param>
/// <param name="Title">Notebook title.</param>
/// <param name="CreatedAt">Notebook creation time.</param>
public sealed record PinPackManifest(int SchemaVersion, Guid NotebookId, string Title, DateTimeOffset CreatedAt)
{
    /// <summary>File extension for new teaching packages.</summary>
    public const string FileExtension = ".pinpack";

    /// <summary>Identifier stored in the manifest.</summary>
    public const string FormatIdentifier = "nootbook.package";

    /// <summary>Format identifier.</summary>
    public string Format { get; init; } = FormatIdentifier;

    /// <summary>Packaging rules version.</summary>
    public int FormatVersion { get; init; } = 1;

    /// <summary>Format status.</summary>
    public string Status { get; init; } = "stable";

    /// <summary><c>text-only</c> or <c>with-audio</c>.</summary>
    public string ExportMode { get; init; } = "text-only";

    /// <summary>Rights are never inferred.</summary>
    public string RightsStatus { get; init; } = "unknown";

    /// <summary>Optional origin or attribution supplied by the exporter.</summary>
    public string? Source { get; init; }

    /// <summary>Committed notebook revision at export time.</summary>
    public long Revision { get; init; }

    /// <summary>Archive path of the cover image, when the package has one.</summary>
    public string? Cover { get; init; }

    /// <summary>Archive names allowed for a cover image.</summary>
    public static IReadOnlyList<string> CoverNames { get; } = ["cover.png", "cover.jpg", "cover.webp"];

    /// <summary>Every packaged file except the manifest.</summary>
    public IReadOnlyList<PackageFile> Files { get; init; } = [];
}
