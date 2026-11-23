using NootBook.Desktop.Services;

namespace NootBook.Desktop.ViewModels;

/// <summary>Which side of the subtitles a batch text edit touches.</summary>
internal enum SubtitleTextScope { Both, Original, Translation }

/// <summary>One line a batch text edit would change; an empty <see cref="Original"/> means the line is removed.</summary>
internal sealed record SubtitleTextChange(Guid DialogueId, string BeforeOriginal, string? BeforeTranslation, string Original, string? Translation)
{
    internal bool RemovesLine => Original.Length == 0;
}

public partial class NotebookViewModel
{
    /// <summary>Lists the lines a batch text edit would change, without saving anything.</summary>
    internal IReadOnlyList<SubtitleTextChange> PreviewTextEdit(Func<string, string> transform, SubtitleTextScope scope)
    {
        var changes = new List<SubtitleTextChange>();
        foreach (var dialogue in notebook.Dialogues)
        {
            var original = scope == SubtitleTextScope.Translation ? dialogue.OriginalText : transform(dialogue.OriginalText);
            var translation = dialogue.Translation is null || scope == SubtitleTextScope.Original
                ? dialogue.Translation : transform(dialogue.Translation);
            if (string.IsNullOrWhiteSpace(translation))
                translation = null;
            if (original != dialogue.OriginalText || translation != dialogue.Translation)
                changes.Add(new(dialogue.Id, dialogue.OriginalText, dialogue.Translation, original.Trim(), translation));
        }
        return changes;
    }

    /// <summary>Applies previewed changes as one edit, so a single undo restores every line.</summary>
    internal Task<bool> ApplyTextEditAsync(IReadOnlyList<SubtitleTextChange> changes)
    {
        if (changes.Count == 0)
            return Task.FromResult(false);
        var byId = changes.ToDictionary(change => change.DialogueId);
        return CommitEditAsync(current =>
        {
            var edited = current;
            foreach (var dialogue in current.Dialogues)
            {
                if (!byId.TryGetValue(dialogue.Id, out var change))
                    continue;
                if (change.RemovesLine)
                {
                    edited = edited.RemoveDialogue(dialogue.Id);
                    continue;
                }
                var textChanged = change.Original != dialogue.OriginalText || change.Translation != dialogue.Translation;
                edited = edited.UpdateDialogue(dialogue with
                {
                    OriginalText = change.Original,
                    Translation = change.Translation,
                    Analysis = textChanged ? null : dialogue.Analysis,
                });
            }
            return edited;
        }, string.Format(UiStrings.Get("UiSubtitleBatchApplied"), changes.Count), UiStrings.Get("UiEditSaveLineFailed"));
    }
}
