using NootBook.Application.Analysis;
using NootBook.Desktop.Services;

namespace NootBook.Desktop.ViewModels;

public partial class NotebookViewModel
{
    internal async Task<TranslationRepairDraft> PreviewTranslationRepairAsync(AiProfile profile, string model, bool allowSupplement,
        IReadOnlySet<Guid>? selectedLines, IProgress<int> progress, CancellationToken cancellationToken, bool directTranslation = false)
    {
        if (IsBusy || Analysis is null || !CanImportTranslationFile || notebook.Sources.Count > 1)
            throw new UiException("UiSubtitleRepairNeedsSource");
        var before = notebook;
        var translations = directTranslation ? [] : TranslationCuesFor(before.Sources.SingleOrDefault()).ToArray();
        IsBusy = true;
        try
        {
            var (provider, maxTokens) = await Analysis.CreateTranslationProviderAsync(profile, model, Directory, cancellationToken);
            var preview = await Task.Run(() => SubtitleTranslationRepair.PreviewAsync(before, translations, provider,
                allowSupplement, maxTokens, progress, cancellationToken, selectedLines, directTranslation), cancellationToken);
            return new(before.Revision, preview);
        }
        finally
        {
            IsBusy = false;
        }
    }

    internal async Task<bool> ApplyTranslationRepairAsync(TranslationRepairDraft draft)
    {
        if (IsBusy || draft.Preview.Changes.Count == 0)
            return false;
        if (HasUnsavedChanges())
            throw new UiException("UiSubtitleRepairUnsaved");
        if (notebook.Revision != draft.Revision)
            throw new UiException("UiSubtitleRepairStale");

        var replacements = draft.Preview.Changes.ToDictionary(change => change.After.Id, change => change.After);
        return await CommitEditAsync(current => current with
        {
            Dialogues = current.Dialogues.Select(dialogue => replacements.GetValueOrDefault(dialogue.Id, dialogue)).ToArray(),
        }, UiStrings.Get("UiSubtitleRepairApplied"), UiStrings.Get("UiSubtitleRepairApplyFailed"));
    }
}

internal sealed record TranslationRepairDraft(long Revision, SubtitleTranslationPreview Preview);
