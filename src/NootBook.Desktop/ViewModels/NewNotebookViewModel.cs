using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using NootBook.Application.Common;
using NootBook.Application.Media;
using NootBook.Application.Notebooks.BuildNotebook;
using NootBook.Domain.Media;
using NootBook.Domain.Notebooks;
using NootBook.Desktop.Services;
using NootBook.Domain.Subtitles;
using NootBook.Infrastructure.Media;
using NootBook.Infrastructure.Persistence;
using NootBook.Infrastructure.Subtitles;

namespace NootBook.Desktop.ViewModels;

/// <summary>Create a Notebook from source subtitles and optional translation subtitles and media.</summary>
/// <param name="createHandler">Creates the BuildNotebook use case.</param>
/// <param name="onBuilt">Opens the saved notebook and starts analysis on its page.</param>
/// <param name="analysis">Automatic provider configuration; absent means the supplied offline handler.</param>
/// <param name="existingDirectory">Existing notebook to receive its first subtitle source.</param>
/// <param name="sourceLanguage">Initial source language tag.</param>
/// <param name="targetLanguage">Initial explanation language tag.</param>
public partial class NewNotebookViewModel(
    Func<BuildNotebookHandler> createHandler,
    Func<string, Task> onBuilt,
    AnalysisRunViewModel? analysis = null, string? existingDirectory = null,
    string sourceLanguage = "en", string targetLanguage = "zh-Hant") : ViewModelBase
{
    private static readonly NotebookLanguageOption[] CommonLanguages =
        new[] { "en", "zh-Hant", "zh-Hans", "ja", "ko", "fr", "de", "es", "it", "pt", "pt-BR", "ru",
            "vi", "th", "id", "ms", "hi", "ar" }
        .Select(tag => new NotebookLanguageOption(tag, $"{CultureInfo.GetCultureInfo(tag).NativeName} ({tag})"))
        .ToArray();
    private static readonly NotebookLanguageOption CustomLanguage = new(null, null);

    private CancellationTokenSource? cancellation;
    internal Func<Task<bool>>? ConfirmAudioToolsAsync { get; set; }
    internal (Guid Id, long Revision)? ExpectedEmptyNotebook { get; init; }

    internal Func<bool>? ValidateMediaDetails { get; set; }
    internal Action<MediaKind, NotebookMediaDetails?>? CheckMediaPosition { get; init; }

    /// <summary>Current optional material details, including a selected group and episode or unit numbers.</summary>
    [ObservableProperty]
    public partial NotebookMediaDetails? MediaDetails { get; set; }

    /// <summary>Groups already present on the shelf.</summary>
    public IReadOnlyList<NotebookMediaGroupChoice> MediaGroups { get; init; } = [];
    internal string? ExpectedVideoHash { get; init; }
    internal static EmbeddedSubtitles EmbeddedTracks => new(MediaToolLocator.Resolve("ffmpeg"), MediaToolLocator.Resolve("ffprobe"));

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SourceTrackLabel), nameof(StatusText))]
    [NotifyCanExecuteChangedFor(nameof(BuildCommand))]
    internal partial EmbeddedSubtitleTrack? SourceTrack { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(TargetTrackLabel))]
    internal partial EmbeddedSubtitleTrack? TargetTrack { get; set; }

    /// <summary>Currently selected embedded original subtitle track.</summary>
    public string? SourceTrackLabel => SourceTrack is { } track ? TrackLabel(track) : null;

    /// <summary>Currently selected embedded translation track.</summary>
    public string? TargetTrackLabel => TargetTrack is { } track ? TrackLabel(track) : null;

    internal static string TrackLabel(EmbeddedSubtitleTrack track) =>
        string.Join(" · ", new[] { $"#{track.Index}", track.Language, track.Title, track.Codec }.Where(label => !string.IsNullOrWhiteSpace(label)));

    partial void OnVideoPathChanged(string? value)
    {
        SourceTrack = TargetTrack = null;
        GeneratedOriginalSubtitles = null;
        MaterialChanged();
    }

    partial void OnTargetPathChanged(string? value)
    {
        if (!string.IsNullOrWhiteSpace(value))
            TargetTrack = null;
        MaterialChanged();
    }

    internal void SelectTrack(bool original, EmbeddedSubtitleTrack track)
    {
        if (original)
        {
            GeneratedOriginalSubtitles = null;
            SourcePath = null;
            SourceTrack = track;
            if (string.IsNullOrWhiteSpace(Title))
                Title = Path.GetFileNameWithoutExtension(VideoPath) ?? "";
        }
        else
        {
            TargetPath = null;
            TargetTrack = track;
        }
    }

    internal void ReportMaterialError(Exception exception) =>
        Message = string.Format(UiStrings.Get("UiCreateNotebookFailed"), UiStrings.ErrorDetail(exception));

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasGeneratedOriginal), nameof(StatusText))]
    [NotifyCanExecuteChangedFor(nameof(BuildCommand))]
    private partial string? GeneratedOriginalSubtitles { get; set; }

    /// <summary>Whether the current original subtitle input is an accepted transcription preview.</summary>
    public bool HasGeneratedOriginal => GeneratedOriginalSubtitles is not null;

    internal void UseGeneratedOriginal(string subtitles)
    {
        SourcePath = null;
        SourceTrack = null;
        SourceOffsetMs = 0;
        ImportSubtitles = true;
        GeneratedOriginalSubtitles = subtitles;
        if (string.IsNullOrWhiteSpace(Title))
            Title = Path.GetFileNameWithoutExtension(VideoPath) ?? "";
    }

    internal void ClearGeneratedOriginal() => GeneratedOriginalSubtitles = null;

    /// <summary>Language choices shared by both selectors.</summary>
    internal static IReadOnlyList<NotebookLanguageOption> AvailableLanguages { get; } = [.. CommonLanguages, CustomLanguage];

    /// <summary>Supported language choices and the custom language-tag option.</summary>
    public IReadOnlyList<NotebookLanguageOption> Languages => AvailableLanguages;

    private static NotebookLanguageOption FindLanguage(string tag) =>
        CommonLanguages.FirstOrDefault(language => string.Equals(language.Tag, tag, StringComparison.OrdinalIgnoreCase))
        ?? CustomLanguage;

    /// <summary>Automatic provider status and scope for this form.</summary>
    public AnalysisRunViewModel? Analysis { get; } = analysis;

    /// <summary>Selectable media kinds.</summary>
    public IReadOnlyList<MediaKind> Kinds { get; } = Enum.GetValues<MediaKind>();

    /// <summary>Selectable audio formats.</summary>
    public IReadOnlyList<AudioFormat> Formats { get; } = Enum.GetValues<AudioFormat>();

    /// <summary>Latest feedback, displayed beside the create action.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(StatusText))]
    public partial string? Message { get; private set; }

    /// <summary>Explains what is needed to continue or reports the latest import result.</summary>
    public string? StatusText => Message ?? RequiredInputHint;

    private string? RequiredInputHint => ShowSubtitleInputs && !HasGeneratedOriginal && SourceTrack is null && string.IsNullOrWhiteSpace(SourcePath)
        ? UiStrings.Get("UiNewSourceRequired")
        : string.IsNullOrWhiteSpace(Title) ? UiStrings.Get("UiNewTitleRequired") : null;

    /// <summary>Whether the user wants to import subtitles while creating the notebook.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(StatusText))]
    [NotifyPropertyChangedFor(nameof(ShowSubtitleInputs))]
    [NotifyCanExecuteChangedFor(nameof(BuildCommand))]
    public partial bool ImportSubtitles { get; set; } = true;

    /// <summary>Shows subtitle inputs when creating or adding a source.</summary>
    public bool ShowSubtitleInputs => ImportSubtitles || existingDirectory is not null;

    /// <summary>Whether the form is adding a source to an existing notebook.</summary>
    public bool IsAddingSource => existingDirectory is not null;

    /// <summary>Names the action performed by this form.</summary>
    public string SubmitLabel => UiStrings.Get(IsAddingSource ? "UiImportSubtitlesAction" : "UiCreate");

    /// <summary>Default destination displayed when no custom folder is entered.</summary>
    public string SuggestedWorkDirectory => string.IsNullOrWhiteSpace(Title)
        ? UiStrings.Get("UiDefaultWorkFolder")
        : DefaultWorkDirectory(Title);

    /// <summary>Notebook title.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(StatusText))]
    [NotifyCanExecuteChangedFor(nameof(BuildCommand))]
    [NotifyPropertyChangedFor(nameof(SuggestedWorkDirectory))]
    public partial string Title { get; set; } = "";

    /// <summary>Media kind.</summary>
    [ObservableProperty]
    public partial MediaKind Kind { get; set; } = MediaKind.Video;

    /// <summary>Optional local video; without it only text is built.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanGenerateSubtitles))]
    public partial string? VideoPath { get; set; }

    /// <summary>Whether a selected video can be transcribed on this system.</summary>
    public bool CanGenerateSubtitles => LocalSubtitleTranscriber.IsSupported && !string.IsNullOrWhiteSpace(VideoPath);

    /// <summary>Subtitles in the language being learned.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(StatusText))]
    [NotifyCanExecuteChangedFor(nameof(BuildCommand))]
    public partial string? SourcePath { get; set; }

    /// <summary>BCP 47 tag of the source subtitles.</summary>
    public string SourceLanguage => SelectedSourceLanguage.Tag ?? CustomSourceLanguage;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(UsesCustomSourceLanguage))]
    public partial NotebookLanguageOption SelectedSourceLanguage { get; set; } = FindLanguage(sourceLanguage);

    [ObservableProperty]
    public partial string CustomSourceLanguage { get; set; } =
        FindLanguage(sourceLanguage) == CustomLanguage ? sourceLanguage : "";

    /// <summary>Whether to show the custom source language input.</summary>
    public bool UsesCustomSourceLanguage => SelectedSourceLanguage == CustomLanguage;

    /// <summary>Timing correction of the source subtitles.</summary>
    [ObservableProperty]
    public partial decimal? SourceOffsetMs { get; set; } = 0;

    /// <summary>Subtitles in the learner's language.</summary>
    [ObservableProperty]
    public partial string? TargetPath { get; set; }

    /// <summary>BCP 47 tag for explanations and optional translation subtitles.</summary>
    public string TargetLanguage => SelectedTargetLanguage.Tag ?? CustomTargetLanguage;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(UsesCustomTargetLanguage))]
    public partial NotebookLanguageOption SelectedTargetLanguage { get; set; } = FindLanguage(targetLanguage);

    [ObservableProperty]
    public partial string CustomTargetLanguage { get; set; } =
        FindLanguage(targetLanguage) == CustomLanguage ? targetLanguage : "";

    /// <summary>Whether to show the custom explanation language input.</summary>
    public bool UsesCustomTargetLanguage => SelectedTargetLanguage == CustomLanguage;

    /// <summary>Timing correction of the target subtitles.</summary>
    [ObservableProperty]
    public partial decimal? TargetOffsetMs { get; set; } = 0;

    /// <summary>Audio clip format.</summary>
    [ObservableProperty]
    public partial AudioFormat Format { get; set; } = AudioFormat.Opus;

    /// <summary>Padding before and after each extracted clip, in milliseconds.</summary>
    [ObservableProperty]
    public partial decimal? AudioPaddingMs { get; set; } = DesktopPreferences.Load().AudioPaddingMs;

    /// <summary>Work folder; defaults to Documents/NootBook/&lt;title&gt;.</summary>
    [ObservableProperty]
    public partial string? WorkDirectory { get; set; }

    /// <summary>Preview of the current subtitle offsets.</summary>
    [ObservableProperty]
    public partial string? OffsetPreview { get; private set; }

    [RelayCommand]
    private async Task PreviewOffsetsAsync()
    {
        if (!HasGeneratedOriginal && SourceTrack is null && string.IsNullOrWhiteSpace(SourcePath))
        {
            OffsetPreview = UiStrings.Get("UiOffsetSourceRequired");
            return;
        }

        var source = SourcePath;
        var generated = GeneratedOriginalSubtitles;
        var target = TargetPath;
        var sourceTrack = SourceTrack;
        var targetTrack = TargetTrack;
        var media = VideoPath;
        var sourceOffset = (int)(SourceOffsetMs ?? 0);
        var targetOffset = (int)(TargetOffsetMs ?? 0);
        OffsetPreview = UiStrings.Get("UiOffsetPreviewLoading");
        try
        {
            OffsetPreview = await Task.Run(async () =>
            {
                var parser = new SrtSubtitleParser();
                async Task<string> ReadAsync(string? path, EmbeddedSubtitleTrack? track) => track is null
                    ? await JsonFile.ReadUtf8Async(path!)
                    : await EmbeddedTracks.ReadAsync(media!, track);
                var originals = parser.Parse(generated ?? await ReadAsync(source, sourceTrack)).Select(c => c.Shift(sourceOffset)).ToArray();
                var translations = targetTrack is null && string.IsNullOrWhiteSpace(target) ? null :
                    parser.Parse(await ReadAsync(target, targetTrack)).Select(c => c.Shift(targetOffset)).ToArray();
                var dialogues = SubtitleAligner.Align(originals, translations);
                return string.Format(UiStrings.Get("UiOffsetPreviewSummary"), dialogues.Count, dialogues.Count(d => d.RequiresReview)) +
                    string.Join("\n\n", dialogues.Take(5).Select(d =>
                        $"{d.Start:hh\\:mm\\:ss\\.fff}  {d.OriginalText}\n{d.Translation ?? "—"}"));
            });
        }
        catch (Exception exception)
        {
            OffsetPreview = string.Format(UiStrings.Get("UiSubtitlePreviewFailed"), UiStrings.ErrorDetail(exception));
        }
    }

    /// <summary>True while building.</summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(BuildCommand))]
    [NotifyCanExecuteChangedFor(nameof(CancelCommand))]
    public partial bool IsBusy { get; set; }

    partial void OnSourcePathChanged(string? value)
    {
        if (!string.IsNullOrWhiteSpace(value))
        {
            SourceTrack = null;
            GeneratedOriginalSubtitles = null;
        }
        if (string.IsNullOrWhiteSpace(Title) && !string.IsNullOrWhiteSpace(value))
        {
            Title = Path.GetFileNameWithoutExtension(value);
        }
        MaterialChanged();
    }

    private bool CanBuild => !IsBusy && RequiredInputHint is null;

    [RelayCommand(CanExecute = nameof(CanBuild))]
    private Task BuildAsync() => ImportAsync();

    internal async Task ImportAsync(CancellationToken externalToken = default)
    {
        if (!CanBuild || (!IsAddingSource && ValidateMediaDetails?.Invoke() == false))
        {
            return;
        }

        Message = ShowSubtitleInputs ? UiStrings.Get("UiNewImportingSubtitles") : UiStrings.Get("UiNewCreatingEmpty");
        IsBusy = true;
        cancellation = CancellationTokenSource.CreateLinkedTokenSource(externalToken);
        try
        {
            if (!IsAddingSource)
                CheckMediaPosition?.Invoke(Kind, MediaDetails);
            var workDirectory = Path.GetFullPath(existingDirectory ??
                (string.IsNullOrWhiteSpace(WorkDirectory) ? DefaultWorkDirectory(Title) : WorkDirectory));
            var token = cancellation.Token;
            var mediaPath = string.IsNullOrWhiteSpace(VideoPath) ? null : Path.GetFullPath(VideoPath);
            if (mediaPath is not null && !File.Exists(mediaPath))
            {
                Message = UiStrings.Get("UiNewMediaMissing");
                return;
            }
            if (!ShowSubtitleInputs)
            {
                var videoHash = await ReadVideoHashAsync(mediaPath, token);
                var empty = await Task.Run(() => createHandler().CreateEmptyAsync(workDirectory, Title, SourceLanguage, TargetLanguage, token, Kind, MediaDetails), token);
                if (mediaPath is not null && videoHash is not null)
                    await RememberVideoAsync(empty.NotebookId, mediaPath, videoHash);
                await onBuilt(workDirectory);
                Message = null;
                return;
            }

            if (!HasGeneratedOriginal && SourceTrack is null && !File.Exists(SourcePath))
            {
                Message = UiStrings.Get("UiNewSourceMissing");
                return;
            }

            if (!string.IsNullOrWhiteSpace(TargetPath) && !File.Exists(TargetPath))
            {
                Message = UiStrings.Get("UiNewTranslationMissing");
                return;
            }

            if (AudioPaddingMs is not { } padding || padding is < 0 or > BuildNotebookRequest.MaxPaddingMs || padding != decimal.Truncate(padding))
            {
                Message = UiStrings.Get("UiAudioPaddingInputError");
                return;
            }

            if (mediaPath is not null && ConfirmAudioToolsAsync is { } confirm && !await confirm())
            {
                Message = null;
                return;
            }
            if ((SourceTrack is not null && SourceTrack == TargetTrack) ||
                (!HasGeneratedOriginal && SourceTrack is null && TargetTrack is null && !string.IsNullOrWhiteSpace(TargetPath) &&
                    string.Equals(Path.GetFullPath(SourcePath!), Path.GetFullPath(TargetPath),
                        OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal)))
            {
                Message = UiStrings.Get("UiMaterialDistinctSubtitles");
                return;
            }

            var generated = GeneratedOriginalSubtitles;
            var original = generated is not null
                ? InputPath("original")
                : await ResolveInputAsync(SourcePath, SourceTrack, "original");
            var translation = await ResolveInputAsync(TargetPath, TargetTrack, "translation");
            var request = new BuildNotebookRequest(
                new SubtitleInput(original!, SourceLanguage, (int)(SourceOffsetMs ?? 0)),
                translation is null ? null : new SubtitleInput(translation, TargetLanguage, (int)(TargetOffsetMs ?? 0)),
                Title.Trim(),
                workDirectory)
            {
                ExplanationLanguage = TargetLanguage,
                MediaPath = mediaPath,
                MediaKind = Kind,
                MediaDetails = MediaDetails,
                AudioFormat = Format,
                PaddingMs = (int)padding,
            };
            var hash = await ReadVideoHashAsync(mediaPath, token);
            if (ExpectedVideoHash is not null && !string.Equals(hash, ExpectedVideoHash, StringComparison.OrdinalIgnoreCase))
            {
                Message = UiStrings.Get("UiSubtitleImportStale");
                return;
            }
            var notebook = await Task.Run(() => createHandler().PrepareAsync(request, token, ExpectedEmptyNotebook, generated), token);
            if (mediaPath is not null && hash is not null && notebook.Sources.Count == 0)
                await RememberVideoAsync(notebook.NotebookId, mediaPath, hash);
            await onBuilt(request.WorkDirectory);

            async Task<string?> ResolveInputAsync(string? path, EmbeddedSubtitleTrack? track, string role)
            {
                if (track is null)
                    return string.IsNullOrWhiteSpace(path) ? null : path;
                return await PersistInputAsync(await EmbeddedTracks.ReadAsync(mediaPath!, track, token), role);
            }

            async Task<string> PersistInputAsync(string subtitles, string role)
            {
                _ = new SrtSubtitleParser().Parse(subtitles);
                var output = InputPath(role);
                Directory.CreateDirectory(Path.GetDirectoryName(output)!);
                await File.WriteAllTextAsync(output, subtitles, token);
                return output;
            }

            string InputPath(string role) => Path.Combine(workDirectory, "inputs", $"{role}-{Guid.NewGuid():N}.srt");
            Message = null;
        }
        catch (OperationCanceledException)
        {
            Message = UiStrings.Get("UiNewBuildCancelled");
        }
        catch (Exception exception)
        {
            Message = string.Format(UiStrings.Get("UiCreateNotebookFailed"), UiStrings.ErrorDetail(exception));
            DesktopDiagnostics.Failure(Message, exception);
        }
        finally
        {
            IsBusy = false;
            cancellation.Dispose();
            cancellation = null;
        }
    }

    [RelayCommand(CanExecute = nameof(IsBusy))]
    private void Cancel() => cancellation?.Cancel();

    private static Task<string?> ReadVideoHashAsync(string? path, CancellationToken token) =>
        path is null || !MaterialPairing.IsVideo(path) ? Task.FromResult<string?>(null) :
            Task.Run<string?>(async () => await Sha256.OfFileAsync(path, token), token);

    private static async Task RememberVideoAsync(Guid notebookId, string mediaPath, string hash)
    {
        try { await LocalVideoLinks.RememberAsync(new(notebookId, Guid.Empty, mediaPath, hash)); }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or System.Text.Json.JsonException)
        {
            DesktopDiagnostics.Failure(UiStrings.Get("UiVideoResumeFailed"), exception);
        }
    }

    private static string DefaultWorkDirectory(string title)
    {
        var safe = string.Concat(title.Trim().Select(c => Path.GetInvalidFileNameChars().Contains(c) ? '_' : c));
        return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "NootBook", safe);
    }
}

/// <summary>A common BCP 47 language tag or the option to enter a custom tag.</summary>
/// <param name="Tag">The language tag, or null for the custom option.</param>
/// <param name="Name">The display name with the tag, or null for the custom option.</param>
public sealed record NotebookLanguageOption(string? Tag, string? Name)
{
    /// <summary>Text shown in the language dropdown.</summary>
    public string Label => Name ?? UiStrings.Get("UiCustomNotebookLanguage");

    /// <inheritdoc />
    public override string ToString() => Label;
}
