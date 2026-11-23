using NootBook.Desktop.Services;
using NootBook.Application.Notebooks.BuildNotebook;

namespace NootBook.Desktop.ViewModels;

public partial class NotebookViewModel
{
    private string? audioPreviewPath;

    internal void ClearAudioPreview()
    {
        audioPlayer.Stop();
        if (audioPreviewPath is not { } path) return;
        try { System.IO.File.Delete(path); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
        audioPreviewPath = null;
    }

    internal async Task<SourceAudioPreview> PreviewSourceAudioAsync(Guid? sourceId, string file, int padding, CancellationToken token)
    {
        EnsureSubtitleImportReady();
        IsBusy = true;
        try
        {
            ClearAudioPreview();
            var preview = await Task.Run(() => createHandler().PreviewSourceAudioAsync(Directory, sourceId, file, padding, token), token);
            audioPreviewPath = preview.Sample.Path;
            token.ThrowIfCancellationRequested();
            audioPlayer.Play(preview.Sample.Path);
            return preview;
        }
        finally { IsBusy = false; }
    }

    internal async Task SaveSourceAudioAsync(SourceAudioPreview preview, CancellationToken token)
    {
        EnsureSubtitleImportReady();
        IsBusy = true;
        try
        {
            ClearAudioPreview();
            var updated = await Task.Run(() => createHandler().RecutSourceAudioAsync(Directory, preview, cancellationToken: token), token);
            Load(updated);
            undo.Clear();
            redo.Clear();
            NotifyHistoryCommands();
            Message = UiStrings.Get("UiAudioAdjusted");
        }
        finally { IsBusy = false; }
    }

    internal async Task<bool> PreviewAdjustedAudioAsync(Guid sourceId, int followingCues, long startMs, long endMs)
    {
        if (IsBusy) return false;
        if (HasUnsavedChanges() || Expressions.HasUnsavedChanges || Expressions.IsBusy)
        {
            Message = UiStrings.Get("UiAudioAdjustSaveFirst");
            return false;
        }
        IsBusy = true;
        try
        {
            ClearAudioPreview();
            var revision = notebook.Revision;
            var clip = await Task.Run(() => createHandler().PreviewAudioAsync(Directory, sourceId, followingCues, startMs, endMs, revision));
            audioPreviewPath = clip.Path;
            audioPlayer.Play(clip.Path);
            Message = UiStrings.Get("UiAudioPreviewReady");
            return true;
        }
        catch (Exception exception)
        {
            Message = string.Format(UiStrings.Get("UiAudioAdjustFailed"), UiStrings.ErrorDetail(exception));
            return false;
        }
        finally { IsBusy = false; }
    }

    internal async Task<bool> AdjustAudioAsync(Guid sourceId, int followingCues, long startMs, long endMs)
    {
        if (IsBusy) return false;
        if (HasUnsavedChanges() || Expressions.HasUnsavedChanges || Expressions.IsBusy)
        {
            Message = UiStrings.Get("UiAudioAdjustSaveFirst");
            return false;
        }
        IsBusy = true;
        try
        {
            ClearAudioPreview();
            var revision = notebook.Revision;
            var updated = await Task.Run(() => createHandler().AdjustAudioAsync(Directory, sourceId, followingCues, startMs, endMs, revision));
            Load(updated);
            undo.Clear();
            redo.Clear();
            NotifyHistoryCommands();
            Message = UiStrings.Get("UiAudioAdjusted");
            return true;
        }
        catch (Exception exception)
        {
            Message = string.Format(UiStrings.Get("UiAudioAdjustFailed"), UiStrings.ErrorDetail(exception));
            return false;
        }
        finally { IsBusy = false; }
    }
}
