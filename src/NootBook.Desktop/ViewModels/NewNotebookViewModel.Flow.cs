using CommunityToolkit.Mvvm.ComponentModel;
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

    /// <summary>Picking any material means the notebook imports subtitles; an untouched form still creates an empty notebook.</summary>
    private void MaterialChanged()
    {
        if (!string.IsNullOrWhiteSpace(SourcePath) || !string.IsNullOrWhiteSpace(TargetPath) ||
            !string.IsNullOrWhiteSpace(VideoPath) || SourceTrack is not null || TargetTrack is not null || HasGeneratedOriginal)
            ImportSubtitles = true;
        OnPropertyChanged(nameof(CanTranslateAfterBuild));
        OnPropertyChanged(nameof(ShowAfterBuildOptions));
    }

    partial void OnSourceTrackChanged(EmbeddedSubtitleTrack? value) => MaterialChanged();
    partial void OnTargetTrackChanged(EmbeddedSubtitleTrack? value) => MaterialChanged();
    partial void OnImportSubtitlesChanged(bool value) => OnPropertyChanged(nameof(ShowAfterBuildOptions));
    partial void OnWorkDirectoryChanged(string? value) => OnPropertyChanged(nameof(StorageLocation));
    partial void OnTitleChanged(string value) => OnPropertyChanged(nameof(StorageLocation));
}

/// <summary>AI work to offer right after a notebook is created; each still shows its own cost confirmation.</summary>
internal sealed record NotebookAfterBuild(bool Translate, bool Suggest)
{
    internal bool Any => Translate || Suggest;
}
