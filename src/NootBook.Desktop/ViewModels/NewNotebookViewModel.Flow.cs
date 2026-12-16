using CommunityToolkit.Mvvm.ComponentModel;
using NootBook.Desktop.Services;
using NootBook.Infrastructure.Media;

namespace NootBook.Desktop.ViewModels;

/// <summary>Use-case flow of the create form: materials decide what gets imported and which AI follow-ups make sense.</summary>
public partial class NewNotebookViewModel
{
    /// <summary>Shelf category for the new notebook; an existing series or course supplies its own.</summary>
    [ObservableProperty]
    public partial string? Category { get; set; }

    /// <summary>Existing category names offered by the picker.</summary>
    public IReadOnlyList<string> CategoryNames { get; init; } = [];

    /// <summary>Looks up the category of an existing series or course.</summary>
    internal Func<Guid, string?>? GroupCategory { get; init; }

    /// <summary>Choosing an existing series or course adopts its category so the episode lands in the same shelf section.</summary>
    partial void OnMediaDetailsChanged(NootBook.Domain.Notebooks.NotebookMediaDetails? value)
    {
        if (value?.GroupId is { } id && GroupCategory?.Invoke(id) is { } category)
            Category = category;
    }

    /// <summary>Folder the notebook will be written to, custom or default.</summary>
    public string StorageLocation => string.IsNullOrWhiteSpace(WorkDirectory) ? SuggestedWorkDirectory : WorkDirectory!;

    /// <summary>Run AI translation for lines without a translation once the notebook is built.</summary>
    [ObservableProperty]
    public partial bool TranslateAfterBuild { get; set; } = true;

    /// <summary>Ask AI for study-card suggestions once the notebook is built.</summary>
    [ObservableProperty]
    public partial bool SuggestAfterBuild { get; set; }

    /// <summary>Only offered when there is no translation subtitle to align.</summary>
    public bool CanTranslateAfterBuild => string.IsNullOrWhiteSpace(TargetPath) && TargetTrack is null;

    /// <summary>AI follow-ups only apply when a new notebook gets subtitles.</summary>
    public bool ShowAfterBuildOptions => !IsAddingSource && ImportSubtitles;

    /// <summary>The AI follow-ups chosen for the notebook that is about to be built.</summary>
    internal NotebookAfterBuild AfterBuild => new(
        ShowAfterBuildOptions && CanTranslateAfterBuild && TranslateAfterBuild,
        ShowAfterBuildOptions && SuggestAfterBuild);

    /// <summary>Whether an original subtitle file, embedded track or generated transcript is chosen.</summary>
    public bool HasOriginal => HasGeneratedOriginal || SourceTrack is not null || !string.IsNullOrWhiteSpace(SourcePath);

    /// <summary>Whether a translation subtitle file or embedded track is chosen.</summary>
    public bool HasTranslation => !CanTranslateAfterBuild;

    /// <summary>Whether a local video is chosen.</summary>
    public bool HasVideo => !string.IsNullOrWhiteSpace(VideoPath);

    /// <summary>What the original subtitle slot shows: file name, embedded track or generated transcript.</summary>
    public string? OriginalDisplay => HasGeneratedOriginal ? UiStrings.Get("UiSubtitleGeneratedSelected")
        : SourceTrackLabel ?? FileName(SourcePath);

    /// <summary>What the translation slot shows: file name or embedded track.</summary>
    public string? TranslationDisplay => TargetTrackLabel ?? FileName(TargetPath);

    /// <summary>File name of the chosen video.</summary>
    public string? VideoDisplay => FileName(VideoPath);

    /// <summary>「產生字幕」 is only offered for a chosen video that has no original subtitles yet (design §7).</summary>
    public bool ShowGenerateSubtitles => CanGenerateSubtitles && !HasOriginal;

    /// <summary>Original and translation can trade places unless the original is a generated transcript.</summary>
    public bool CanSwapSubtitles => !HasGeneratedOriginal && (HasOriginal || HasTranslation);

    /// <summary>Explains why the create button is disabled, or what an untouched form creates.</summary>
    public string? CreateHint => RequiredInputHint ?? (ShowSubtitleInputs ? null : UiStrings.Get("UiNewEmptyNotebookHint"));

    private static string? FileName(string? path) => string.IsNullOrWhiteSpace(path) ? null : Path.GetFileName(path);

    /// <summary>Picking any material means the notebook imports subtitles; an untouched form still creates an empty notebook.</summary>
    private void MaterialChanged()
    {
        if (!string.IsNullOrWhiteSpace(SourcePath) || !string.IsNullOrWhiteSpace(TargetPath) ||
            !string.IsNullOrWhiteSpace(VideoPath) || SourceTrack is not null || TargetTrack is not null || HasGeneratedOriginal)
            ImportSubtitles = true;
        OnPropertyChanged(nameof(CanTranslateAfterBuild));
        OnPropertyChanged(nameof(ShowAfterBuildOptions));
        OnPropertyChanged(nameof(HasOriginal));
        OnPropertyChanged(nameof(HasTranslation));
        OnPropertyChanged(nameof(HasVideo));
        OnPropertyChanged(nameof(OriginalDisplay));
        OnPropertyChanged(nameof(TranslationDisplay));
        OnPropertyChanged(nameof(VideoDisplay));
        OnPropertyChanged(nameof(ShowGenerateSubtitles));
        OnPropertyChanged(nameof(CanSwapSubtitles));
        OnPropertyChanged(nameof(CreateHint));
    }

    partial void OnGeneratedOriginalSubtitlesChanged(string? value) => MaterialChanged();
    partial void OnSourceTrackChanged(EmbeddedSubtitleTrack? value) => MaterialChanged();
    partial void OnTargetTrackChanged(EmbeddedSubtitleTrack? value) => MaterialChanged();
    partial void OnImportSubtitlesChanged(bool value)
    {
        OnPropertyChanged(nameof(ShowAfterBuildOptions));
        OnPropertyChanged(nameof(CreateHint));
    }
    partial void OnWorkDirectoryChanged(string? value) => OnPropertyChanged(nameof(StorageLocation));
    partial void OnTitleChanged(string value)
    {
        OnPropertyChanged(nameof(StorageLocation));
        OnPropertyChanged(nameof(CreateHint));
    }
}

/// <summary>AI work to offer right after a notebook is created; each still shows its own cost confirmation.</summary>
internal sealed record NotebookAfterBuild(bool Translate, bool Suggest)
{
    internal bool Any => Translate || Suggest;
}
