using NootBook.Application.Media;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using NootBook.Desktop.Services;
using NootBook.Infrastructure.Media;

namespace NootBook.Desktop.Views;

internal partial class VideoStudyWindow
{
    private bool collectingSubtitles;

    private bool CanImportPlayerSubtitles => editor is { CanAddSubtitleSource: true, IsBusy: false } &&
        Sources.SelectedItem is VideoSource { Id: var source } && source == Guid.Empty && timeline.Length == 0;

    private string? CurrentSubtitleVideo => openVideo?.Path ?? pendingVideo;

    private void UpdateSubtitleImportActions()
    {
        SubtitleImportActions.IsVisible = CanImportPlayerSubtitles;
        SubtitleImportActions.IsEnabled = !collectingSubtitles && !videoActionInProgress;
        GenerateSubtitles.IsVisible = LocalSubtitleTranscriber.IsSupported && CurrentSubtitleVideo is not null;
        ManagePlayerSubtitles.IsVisible = editor is { CanImportTranslationFile: true } && timeline.Length > 0;
        ManagePlayerSubtitles.IsEnabled = !collectingSubtitles && !videoActionInProgress && !IsRecordingLine;
        SetToolLabel(ManagePlayerSubtitles, UiStrings.Get(editor?.HasTranslation == true
            ? "UiNotebookManageSubtitles" : "UiNotebookAddTranslation"));
        UpdateChooseVideoButton();
    }

    private async void OnManagePlayerSubtitles(object? sender, RoutedEventArgs e)
    {
        if (IsRecordingLine || editor is not { CanImportTranslationFile: true, IsBusy: false } notebook)
            return;
        await RunVideoActionAsync(async token =>
        {
            var before = notebook.Snapshot.Revision;
            var source = Sources.SelectedItem as VideoSource;
            var activePlayer = player;
            var resume = activePlayer is not null && !await activePlayer.IsPausedAsync(token);
            if (resume)
                await activePlayer!.CommandAsync(token, "set_property", "pause", true);
            try
            {
                var window = new NotebookEditorWindow(notebook, null, true, false, false, false, false, initialSourceId: source?.Id);
                await window.ShowDialog<NotebookEditorAction>(this);
                if (!closing && source is not null && notebook.Snapshot.Revision != before)
                {
                    var snapshot = notebook.Snapshot;
                    var selectedSource = snapshot.Sources.FirstOrDefault(item => item.Id == source.Id);
                    timeline = snapshot.Dialogues.Where(dialogue => selectedSource is null || selectedSource.DialogueOrigins.ContainsKey(dialogue.Id))
                        .OrderBy(dialogue => dialogue.Start)
                        .Select(dialogue => new VideoDialogue(dialogue)).ToArray();
                    RefreshTranscript();
                }
            }
            finally
            {
                if (!closing && resume && ReferenceEquals(player, activePlayer))
                    await activePlayer!.CommandAsync(token, "set_property", "pause", false);
            }
        });
        if (!closing)
            ManagePlayerSubtitles.Focus();
    }

    private async void OnGeneratePlayerSubtitles(object? sender, RoutedEventArgs e)
    {
        if (CurrentSubtitleVideo is not { } video)
            return;

        await CollectPlayerSubtitlesAsync(async token =>
        {
            var subtitles = await LocalSubtitleDialog.ShowAsync(this, video, editor!.Snapshot.SourceLanguage,
                allowOwnerInteraction: true, cancellationToken: token);
            return (null, subtitles);
        });
    }

    private async void OnChoosePlayerSubtitles(object? sender, RoutedEventArgs e) =>
        await CollectPlayerSubtitlesAsync(async token =>
        {
            var selected = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
            {
                Title = UiStrings.Get("UiChooseSourceSubtitles"),
                FileTypeFilter = [new(UiStrings.Get("UiSrtFileType")) { Patterns = MaterialPairing.SubtitlePatterns }],
            });
            token.ThrowIfCancellationRequested();
            return (selected is [var file] ? file.TryGetLocalPath() : null, null);
        });

    private async Task CollectPlayerSubtitlesAsync(Func<CancellationToken, Task<(string? File, string? Text)>> collect)
    {
        if (closing || collectingSubtitles || videoActionInProgress || !CanImportPlayerSubtitles)
            return;

        collectingSubtitles = true;
        UpdateSubtitleImportActions();
        var token = lifetime.Token;
        var video = CurrentSubtitleVideo;
        var videoHash = openVideo?.Sha256 ?? pendingFingerprint;
        var notebook = editor!.Snapshot;
        try
        {
            var (file, text) = await collect(token);
            if (file is null && text is null)
                return;
            token.ThrowIfCancellationRequested();
            if (videoActionInProgress || !CanImportPlayerSubtitles || editor.Snapshot.Revision != notebook.Revision ||
                editor.Snapshot.NotebookId != notebook.NotebookId || CurrentSubtitleVideo != video)
            {
                ShowWindowToast(UiStrings.Get("UiSubtitleImportStale"));
                return;
            }
            await RunVideoActionAsync(async importToken =>
            {
                Status.Text = UiStrings.Get("UiNewImportingSubtitles");
                var draft = editor.CreatePlayerSubtitleImport(video, video is null ? null : videoHash);
                if (text is not null)
                    draft.UseGeneratedOriginal(text);
                else
                    draft.SourcePath = file;
                await draft.ImportAsync(importToken);
                if (closing)
                    return;
                if (editor.Snapshot.Dialogues.Count > 0)
                {
                    timeline = editor.Snapshot.Dialogues.OrderBy(dialogue => dialogue.Start)
                        .Select(dialogue => new VideoDialogue(dialogue)).ToArray();
                    RefreshTranscript();
                    Status.Text = null;
                    ShowWindowToast(UiStrings.Get("UiSubtitleImportReady"));
                }
                else
                {
                    Status.Text = draft.StatusText;
                }
            });
        }
        catch (Exception) when (token.IsCancellationRequested) { }
        catch (Exception exception)
        {
            Status.Text = string.Format(UiStrings.Get("UiSubtitleGenerationFailed"), UiStrings.ErrorDetail(exception));
            DesktopDiagnostics.Failure(Status.Text, exception);
        }
        finally
        {
            collectingSubtitles = false;
            if (!closing)
                UpdateSubtitleImportActions();
        }
    }
}
