using NootBook.Application.Media;
using NootBook.Application.Persistence;
using NootBook.Domain.Common;
using NootBook.Domain.Media;
using NootBook.Domain.Notebooks;

namespace NootBook.Application.Notebooks.BuildNotebook;

/// <summary>Input of the BuildNotebook use case. Persisted in the checkpoint so resume can replay it.</summary>
/// <param name="Source">Subtitles in the language being learned (original audio language).</param>
/// <param name="Target">Optional subtitles in the learner's language (translation).</param>
/// <param name="Title">Notebook title.</param>
/// <param name="WorkDirectory">Absolute work directory.</param>
public sealed record BuildNotebookRequest(SubtitleInput Source, SubtitleInput? Target, string Title, string WorkDirectory)
{
    private readonly string? explanationLanguage;

    /// <summary>Language of AI explanations, defaulting to the translation subtitle language when present.</summary>
    public string ExplanationLanguage
    {
        get => explanationLanguage ?? Target?.Language ?? "zh-Hant";
        init => explanationLanguage = value;
    }

    /// <summary>Largest allowed analysis batch.</summary>
    public const int MaxBatchSize = 80;

    /// <summary>Largest allowed padding per side.</summary>
    public const int MaxPaddingMs = 5000;

    /// <summary>Default audio padding per side, in milliseconds.</summary>
    public const int DefaultPaddingMs = 100;

    /// <summary>Optional local media for audio slicing.</summary>
    public string? MediaPath { get; init; }

    /// <summary>Source organization.</summary>
    public MediaKind MediaKind { get; init; } = MediaKind.Video;

    /// <summary>Optional type-specific details for a new notebook.</summary>
    public NotebookMediaDetails? MediaDetails { get; init; }

    /// <summary>Core dialogues per analysis batch (1..80).</summary>
    public int BatchSize { get; init; } = 50;

    /// <summary>Estimated input token limit for each analysis batch.</summary>
    public int? MaxPromptTokens { get; init; }

    /// <summary>Optional comma-separated card types requested for this analysis.</summary>
    public string? CardKinds { get; init; }

    /// <summary>Zero-based audio stream index.</summary>
    public int AudioTrack { get; init; }

    /// <summary>Padding per side (0..5000 ms), clamped to media bounds.</summary>
    public int PaddingMs { get; init; } = DefaultPaddingMs;

    /// <summary>Audio clip encoding.</summary>
    public AudioFormat AudioFormat { get; init; } = AudioFormat.Opus;

    /// <summary>Optional manually edited alignment file.</summary>
    public string? AlignmentPath { get; init; }

    /// <summary>First dialogue to include (1-based).</summary>
    public int? From { get; init; }

    /// <summary>Last dialogue to include (1-based, inclusive).</summary>
    public int? To { get; init; }

    /// <summary>Validates settings and paths and returns a copy with full paths and normalized language tags.</summary>
    /// <exception cref="ArgumentException">A setting is out of range, a language tag is malformed, or a path collides with a work file.</exception>
    public BuildNotebookRequest Normalize()
    {
        if (BatchSize is < 1 or > MaxBatchSize || MaxPromptTokens is < 1 || AudioTrack < 0 || PaddingMs is < 0 or > MaxPaddingMs ||
            string.IsNullOrWhiteSpace(Title) || !Enum.IsDefined(MediaKind) || !Enum.IsDefined(AudioFormat))
        {
            throw new ArgumentException("Invalid build settings.");
        }

        if (!Path.IsPathFullyQualified(WorkDirectory))
        {
            throw new ArgumentException("Work directory must be absolute.");
        }

        var normalized = this with
        {
            Source = Source.Normalize(),
            Target = Target?.Normalize(),
            ExplanationLanguage = LanguageTag.Normalize(ExplanationLanguage),
            MediaDetails = NotebookMediaDetails.Normalize(MediaKind, MediaDetails),
        };
        string?[] inputs = [normalized.Source.Path, normalized.Target?.Path, MediaPath];
        if (inputs.OfType<string>().Any(path => WorkDirectoryLayout.IsReserved(WorkDirectory, path)))
        {
            throw new ArgumentException("Input path collides with a work output file.");
        }

        return normalized;
    }
}
