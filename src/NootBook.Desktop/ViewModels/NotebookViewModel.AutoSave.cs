using NootBook.Desktop.Services;

namespace NootBook.Desktop.ViewModels;

/// <summary>
/// Subtitle edits save themselves: when another line is selected, the tab changes, video study opens or the
/// page is left. Auto-saves keep a line's review state; "mark as confirmed" is the explicit review action.
/// </summary>
public partial class NotebookViewModel
{
    private Task lastAutoSave = Task.CompletedTask;

    private sealed record EditDraft(DialogueItemViewModel Item, string Start, string End, string Original, string Translation);

    private EditDraft? CurrentDraft() => Selected is { } item && HasUnsavedChanges()
        ? new(item, EditStart, EditEnd, EditOriginal, EditTranslation) : null;

    partial void OnSelectedChanging(DialogueItemViewModel? oldValue, DialogueItemViewModel? newValue)
    {
        // Reloads after a commit also reselect lines; those run while busy and must not save again.
        if (IsBusy || CurrentDraft() is not { } draft)
            return;
        QueueAutoSave(draft);
    }

    partial void OnSelectedTabChanged(int value)
    {
        if (!IsBusy && CurrentDraft() is { } draft)
            QueueAutoSave(draft);
    }

    /// <summary>Saves pending subtitle edits; false when they could not be saved, so callers can stay put.</summary>
    internal async Task<bool> FlushEditsAsync()
    {
        await lastAutoSave;
        return CurrentDraft() is not { } draft || await SaveDraftAsync(draft);
    }

    private void QueueAutoSave(EditDraft draft)
    {
        var previous = lastAutoSave;
        lastAutoSave = SaveAfterAsync(previous, draft);

        async Task SaveAfterAsync(Task before, EditDraft pending)
        {
            // Let the selection change finish first so the save restores the newly selected line.
            await Task.Yield();
            await before;
            await SaveDraftAsync(pending);
        }
    }

    private async Task<bool> SaveDraftAsync(EditDraft draft)
    {
        var current = notebook.Dialogues.FirstOrDefault(dialogue => dialogue.Id == draft.Item.Dialogue.Id);
        if (current is null)
            return true;
        try
        {
            var edited = current.Edit(ParseTime(draft.Start), ParseTime(draft.End), draft.Original, draft.Translation)
                with { AlignmentStatus = current.AlignmentStatus };
            if (edited == current)
                return true;
            var message = edited.Audio is null && current.Audio is not null
                ? UiStrings.Get("UiEditAudioRefreshRequired") : UiStrings.Get("UiEditLineAutoSaved");
            return await CommitEditAsync(n => n.UpdateDialogue(edited), message, UiStrings.Get("UiEditSaveLineFailed"));
        }
        catch (Exception exception) when (exception is FormatException or InvalidDataException or IOException or KeyNotFoundException)
        {
            Message = string.Format(UiStrings.Get("UiNotebookSaveFailed"), UiStrings.ErrorDetail(exception));
            return false;
        }
    }
}
