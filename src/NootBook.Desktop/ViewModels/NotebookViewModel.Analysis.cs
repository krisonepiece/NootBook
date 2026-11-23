using System.Text;
using CommunityToolkit.Mvvm.ComponentModel;
using NootBook.Application.Analysis;
using NootBook.Application.Notebooks.BuildNotebook;
using NootBook.Application.Persistence;
using NootBook.Desktop.Services;

namespace NootBook.Desktop.ViewModels;

public partial class NotebookViewModel
{
    private int skippedSentences;

    /// <summary>Range and state of the current or most recently completed analysis batch.</summary>
    [ObservableProperty]
    public partial string? CurrentBatchLabel { get; private set; }

    /// <summary>Original subtitles, translations and context included in that batch.</summary>
    [ObservableProperty]
    public partial string CurrentBatchInput { get; private set; } = "";

    /// <summary>Whether the batch subtitle preview is expanded.</summary>
    [ObservableProperty]
    public partial bool IsBatchExpanded { get; set; } = true;

    private void ApplyBatchProgress(NotebookAnalysisBatchProgress batch, bool restored = false)
    {
        var stage = UiStrings.Get(batch.Results is not null ? batch.FromCache ? "UiBatchCached" : "UiBatchCompleted"
            : batch.FromCache ? "UiBatchReadingCache" : "UiBatchQueued");
        CurrentBatchLabel = string.Format(UiStrings.Get("UiBatchProgress"), batch.Number, batch.Total,
            batch.FirstIndex + 1, batch.FirstIndex + batch.Input.Items.Count, stage);
        if (batch.Results is null || restored)
        {
            CurrentBatchInput = FormatBatchInput(batch.Input, batch.FirstIndex);
        }

        if (batch.Results is null)
        {
            if (LearningCards.Count == 0)
            {
                LearningCardsHint = UiStrings.Get("UiSuggestionsWaiting");
            }

            return;
        }

        skippedSentences += batch.SkippedSentences;
        if (batch.SkippedSentences > 0)
        {
            CurrentBatchLabel += " · " + string.Format(UiStrings.Get("UiBatchSkippedSentences"), batch.SkippedSentences);
        }

        var dismissed = notebook.DismissedExpressions.ToHashSet();
        var previousSelection = SelectedLearningCard;
        for (var offset = 0; offset < batch.Results.Count; offset++)
        {
            var dialogue = batch.Results[offset];
            if (dialogue.Analysis?.Cards is not { } cards)
            {
                continue;
            }

            var existing = LearningCards.Where(item => item.SourceId == dialogue.Id).ToArray();
            var insertion = existing.Length == 0
                ? LearningCards.Count
                : LearningCards.IndexOf(existing[0]);
            foreach (var item in existing)
            {
                LearningCards.Remove(item);
            }

            foreach (var card in cards)
            {
                if (dismissed.Contains(new(dialogue.Id, card.Quote)))
                {
                    continue;
                }

                if (LearningCardSources.Resolve(batch.Sources, batch.FirstIndex + offset, card) is { } sources)
                {
                    var retained = existing.FirstOrDefault(item => item.Card.SourceFingerprint == card.SourceFingerprint &&
                        item.Card.FollowingCues == card.FollowingCues)?.Audio;
                    LearningCards.Insert(insertion++, CreateSuggestion(card, sources, retained));
                }
            }
        }

        ApplyLearningCardFilter(previousSelection);
        LearningCardsHint = LearningCards.Count > 0 ? null : UiStrings.Get("UiSuggestionsNoBatchCards");
    }

    private async Task<bool> RestoreAnalysisAsync()
    {
        var snapshot = notebook;
        WorkState? state;
        IReadOnlyList<NotebookAnalysisBatchProgress> batches;
        try
        {
            (state, batches) = await Task.Run(async () =>
            {
                var checkpoint = await workStore.LoadAsync(Directory);
                return (checkpoint, checkpoint is null ? [] : BuildNotebookHandler.RestoreAnalysis(snapshot, checkpoint));
            });
        }
        catch (Exception exception) when (exception is IOException or InvalidDataException or UnauthorizedAccessException or
            System.Text.Json.JsonException or Microsoft.Data.Sqlite.SqliteException)
        {
            DesktopDiagnostics.Failure("Could not load completed analysis batches.", exception);
            Message ??= string.Format(UiStrings.Get("UiBatchRestoreFailed"), UiStrings.ErrorDetail(exception));
            return false;
        }

        if (state is null || state.Status == WorkStatus.Succeeded || !ReferenceEquals(notebook, snapshot))
            return false;

        skippedSentences = 0;
        foreach (var batch in batches)
        {
            ApplyBatchProgress(batch, restored: true);
        }

        if (Message is null && state.Status is WorkStatus.Failed or WorkStatus.Cancelled or WorkStatus.Running)
        {
            Message = state.Status == WorkStatus.Failed && state.Error is { } error
                ? string.Format(UiStrings.Get("UiBatchInterrupted"), error)
                : UiStrings.Get("UiBatchIncomplete");
        }
        return batches.Count > 0;
    }

    private static string FormatBatchInput(SubtitleAnalysisBatch batch, int first)
    {
        var text = new StringBuilder();
        for (var i = 0; i < batch.Before.Count; i++)
        {
            Append(UiStrings.Get("UiBatchBefore"), batch.Before[i].Text, batch.Before[i].Translation);
        }

        for (var i = 0; i < batch.Items.Count; i++)
        {
            Append($"{first + i + 1}", batch.Items[i].OriginalText, batch.Items[i].Translation);
        }

        foreach (var cue in batch.After)
        {
            Append(UiStrings.Get("UiBatchAfter"), cue.Text, cue.Translation);
        }

        return text.ToString().TrimEnd();

        void Append(string label, string original, string? translation)
        {
            text.Append(label).Append("  ").AppendLine(original);
            if (translation is not null)
            {
                text.Append("     ").AppendLine(translation);
            }
        }
    }
}
