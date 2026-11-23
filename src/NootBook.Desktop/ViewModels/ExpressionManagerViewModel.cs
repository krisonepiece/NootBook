using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using NootBook.Application.Notebooks.Expressions;
using NootBook.Application.Persistence;
using NootBook.Domain.Notebooks;
using NootBook.Desktop.Services;

namespace NootBook.Desktop.ViewModels;

/// <summary>Notebook-scoped expression review and curation; loading never invokes AI.</summary>
/// <param name="directory">Local work directory.</param>
/// <param name="store">Read-only checkpoint access.</param>
/// <param name="commit">Uses the notebook editor's revision protection and undo history.</param>
/// <param name="navigate">Navigates to a source dialogue without writing it.</param>
public partial class ExpressionManagerViewModel(
    string directory, IWorkStore store, Func<Func<Notebook, Notebook>, Task<bool>> commit, Action<Guid> navigate) : ViewModelBase
{
    private Notebook notebook = null!;
    private WorkState? state;
    private List<ExpressionItemViewModel> all = [];
    private (string Quote, string Form, string Meaning, Guid? Source) baseline;

    /// <summary>Current source choices, including sentences with no AI analysis.</summary>
    public ObservableCollection<DialogueItemViewModel> Sources { get; } = [];

    /// <summary>Filtered adopted expressions and AI drafts.</summary>
    public ObservableCollection<ExpressionItemViewModel> Items { get; } = [];

    /// <summary>Selected expression or candidate.</summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(RequestDeleteCommand))]
    [NotifyCanExecuteChangedFor(nameof(GoToSourceCommand))]
    public partial ExpressionItemViewModel? Selected { get; set; }

    /// <summary>Current source for a new or edited expression.</summary>
    [ObservableProperty]
    public partial DialogueItemViewModel? Source { get; set; }

    /// <summary>Verbatim excerpt; dictionary forms belong in a separate field.</summary>
    [ObservableProperty]
    public partial string Quote { get; set; } = "";

    /// <summary>Optional canonical form.</summary>
    [ObservableProperty]
    public partial string DictionaryForm { get; set; } = "";

    /// <summary>Human-reviewed meaning or notes.</summary>
    [ObservableProperty]
    public partial string Meaning { get; set; } = "";

    /// <summary>Local search over text, source, dictionary form and meaning.</summary>
    [ObservableProperty]
    public partial string Search { get; set; } = "";

    /// <summary>Stable status filter identifier, independent of its display language.</summary>
    [ObservableProperty]
    public partial string Filter { get; set; } = "all";

    /// <summary>Counts, including drafts from incomplete builds.</summary>
    [ObservableProperty]
    public partial string Summary { get; set; } = "";

    /// <summary>Loading or editing status.</summary>
    [ObservableProperty]
    public partial string? Message { get; set; }

    /// <summary>True while local data is being read or edited.</summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(SaveCommand))]
    [NotifyCanExecuteChangedFor(nameof(RefreshCommand))]
    [NotifyCanExecuteChangedFor(nameof(NewCommand))]
    [NotifyCanExecuteChangedFor(nameof(RequestDeleteCommand))]
    [NotifyCanExecuteChangedFor(nameof(ConfirmDeleteCommand))]
    public partial bool IsBusy { get; set; }

    /// <summary>Explicit confirmation before deleting or dismissing an expression.</summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ConfirmDeleteCommand))]
    public partial bool IsDeleteConfirmationVisible { get; set; }

    /// <summary>Whether the current expression fields differ from their last loaded values.</summary>
    public bool HasUnsavedChanges => (Quote, DictionaryForm, Meaning, Source?.Dialogue.Id) != baseline;

    /// <summary>Replaces the committed snapshot after an edit, rebuild or undo.</summary>
    /// <param name="value">Current notebook revision.</param>
    public void SetNotebook(Notebook value)
    {
        notebook = value;
        var sourceId = Source?.Dialogue.Id;
        Sources.Clear();
        foreach (var item in value.Dialogues.Select((d, i) => new DialogueItemViewModel(d, i + 1)))
        {
            Sources.Add(item);
        }

        Source = Sources.FirstOrDefault(s => s.Dialogue.Id == sourceId) ?? Sources.FirstOrDefault();
        RebuildItems();
        SetBaseline();
    }

    partial void OnSearchChanged(string value) => ApplyFilter();
    partial void OnFilterChanged(string value) => ApplyFilter();

    partial void OnSelectedChanged(ExpressionItemViewModel? value)
    {
        IsDeleteConfirmationVisible = false;
        Source = Sources.FirstOrDefault(s => s.Dialogue.Id == value?.Key.DialogueId) ?? (value is null ? Source : null);
        Quote = value?.Saved?.Quote ?? (value?.Candidate?.MatchesSource == true ? value.Text : "");
        DictionaryForm = value?.Saved?.DictionaryForm ?? (value?.Candidate?.MatchesSource == false ? value.Text : "");
        Meaning = value?.Saved?.Meaning ?? "";
        SetBaseline();
        Message = value?.Candidate?.MatchesSource == false
            ? UiStrings.Get("UiExpressionQuoteMismatch") : null;
    }

    private bool CanEdit => !IsBusy;
    private bool CanDelete => !IsBusy && Selected is not null;
    private bool CanNavigate => Selected?.Source is not null;
    private bool CanConfirmDelete => CanDelete && IsDeleteConfirmationVisible;

    /// <summary>Reads existing successful drafts; no credentials or network access.</summary>
    [RelayCommand(CanExecute = nameof(CanEdit))]
    public async Task RefreshAsync()
    {
        if (HasUnsavedChanges)
        {
            Message = UiStrings.Get("UiExpressionSaveBeforeRefresh");
            return;
        }

        IsBusy = true;
        try
        {
            var loaded = await store.LoadAsync(directory);
            _ = ExpressionCatalog.Collect(notebook, loaded);
            state = loaded;
            RebuildItems();
            Message = state?.Status == WorkStatus.Failed
                ? UiStrings.Get("UiExpressionInterruptedDrafts")
                : UiStrings.Get("UiExpressionDraftsLoaded");
        }
        catch (Exception exception) when (exception is IOException or InvalidDataException or UnauthorizedAccessException or System.Text.Json.JsonException)
        {
            Message = string.Format(UiStrings.Get("UiExpressionDraftLoadFailed"), UiStrings.ErrorDetail(exception));
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand(CanExecute = nameof(CanEdit))]
    private void New()
    {
        Selected = null;
        Quote = "";
        DictionaryForm = "";
        Meaning = "";
        Source ??= Sources.FirstOrDefault();
        IsDeleteConfirmationVisible = false;
        SetBaseline();
        Message = UiStrings.Get("UiExpressionNewHint");
    }

    [RelayCommand(CanExecute = nameof(CanEdit))]
    private async Task SaveAsync()
    {
        if (Source is not { } source)
        {
            Message = UiStrings.Get("UiExpressionChooseCurrentSource");
            return;
        }

        var selected = Selected;
        var quote = Quote;
        var form = DictionaryForm;
        var meaning = Meaning;
        IsBusy = true;
        try
        {
            var saved = await commit(n =>
            {
                var updated = n.SaveExpression(selected?.Saved?.Id, source.Dialogue.Id, quote, form, meaning);
                return selected?.Candidate is { } candidate ? updated.DismissExpression(candidate.Key) : updated;
            });
            if (saved)
            {
                var adopted = Items.FirstOrDefault(i => i.Saved is { } entry && entry.DialogueId == source.Dialogue.Id && entry.Quote == quote.Trim());
                if (adopted is null)
                {
                    New();
                }
                else
                {
                    Selected = adopted;
                }
            }

            Message = saved ? UiStrings.Get("UiExpressionSaved") : UiStrings.Get("UiExpressionSaveFailedHint");
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand(CanExecute = nameof(CanDelete))]
    private void RequestDelete() => IsDeleteConfirmationVisible = true;

    [RelayCommand]
    private void CancelDelete() => IsDeleteConfirmationVisible = false;

    [RelayCommand(CanExecute = nameof(CanConfirmDelete))]
    private async Task ConfirmDeleteAsync()
    {
        if (Selected is not { } selected)
        {
            return;
        }

        IsBusy = true;
        try
        {
            var saved = await commit(n => selected.Saved is { } entry ? n.RemoveExpression(entry.Id) : n.DismissExpression(selected.Key));
            Message = saved ? UiStrings.Get("UiExpressionDeleted") : UiStrings.Get("UiExpressionDeleteFailedHint");
            IsDeleteConfirmationVisible = false;
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand(CanExecute = nameof(CanNavigate))]
    private void GoToSource() => navigate(Selected!.Key.DialogueId);

    private void SetBaseline() => baseline = (Quote, DictionaryForm, Meaning, Source?.Dialogue.Id);

    private void RebuildItems()
    {
        var selectedId = Selected?.Saved?.Id;
        var selectedKey = Selected?.Key;
        var sources = Sources.ToDictionary(s => s.Dialogue.Id);
        all = notebook.Expressions.Select(e => new ExpressionItemViewModel(e, null, sources.GetValueOrDefault(e.DialogueId)))
            .Concat(ExpressionCatalog.Collect(notebook, state).Select(c => new ExpressionItemViewModel(null, c, sources.GetValueOrDefault(c.Key.DialogueId))))
            .ToList();
        ApplyFilter();
        Selected = Items.FirstOrDefault(i => selectedId is not null ? i.Saved?.Id == selectedId : selectedKey is not null && i.Key == selectedKey);
        Summary = string.Format(UiStrings.Get("UiExpressionSummary"), notebook.Expressions.Count, all.Count(i => i.Candidate is not null), all.Count(NeedsReview));
    }

    private void ApplyFilter()
    {
        Items.Clear();
        foreach (var item in all.Where(i =>
            (Filter != "adopted" || i.Saved is not null) && (Filter != "draft" || i.Candidate is not null) &&
            (Filter != "review" || NeedsReview(i)) &&
            (string.IsNullOrWhiteSpace(Search) || $"{i.Text}\n{i.DictionaryForm}\n{i.Meaning}\n{i.SourceText}".Contains(Search.Trim(), StringComparison.OrdinalIgnoreCase))))
        {
            Items.Add(item);
        }
    }

    private static bool NeedsReview(ExpressionItemViewModel item) => item.Source is null ||
        (item.Saved is { } saved ? item.Source.OriginalText != saved.SourceText : item.Candidate is { } c && (!c.MatchesSource || c.SourceChanged));
}
