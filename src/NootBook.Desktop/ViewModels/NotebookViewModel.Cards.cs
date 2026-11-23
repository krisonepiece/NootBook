using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using NootBook.Application.Analysis;
using NootBook.Desktop.Services;
using NootBook.Domain.Dialogues;
using NootBook.Domain.Notebooks;
using NootBook.Package.Sqlite;

namespace NootBook.Desktop.ViewModels;

public partial class NotebookViewModel
{
    private readonly record struct SuggestionKey(string Kind, string Text, string Source);
    private HashSet<SuggestionKey> savedSuggestionKeys = [];

    /// <summary>Requests word suggestions in the next analysis.</summary>
    [ObservableProperty]
    public partial bool SuggestWords { get; set; } = true;

    /// <summary>Requests phrase suggestions in the next analysis.</summary>
    [ObservableProperty]
    public partial bool SuggestPhrases { get; set; } = true;

    /// <summary>Requests sentence suggestions in the next analysis.</summary>
    [ObservableProperty]
    public partial bool SuggestSentences { get; set; } = true;

    internal Action? AddSubtitleSource { get; set; }

    internal Func<string, IReadOnlyCollection<Guid>, Task>? CreateThemedCopy { get; set; }

    /// <summary>Whether this notebook can receive its first subtitle source.</summary>
    public bool CanAddSubtitleSource => !HasBuildSource && Snapshot.Dialogues.Count == 0;

    /// <summary>Saved cards shown in the notebook.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSavedCards))]
    public partial IReadOnlyList<PinCard> SavedCards { get; private set; } = [];

    /// <summary>Whether the notebook contains any saved cards.</summary>
    public bool HasSavedCards => SavedCards.Count > 0;

    /// <summary>Available filters for saved cards.</summary>
    public IReadOnlyList<string> SavedCardLevels { get; } =
        [UiStrings.Get("UiAnyLevel"), ..LearningCard.CefrLevels, UiStrings.Get("UiUnratedLevel")];

    /// <summary>Selected level filter. The first option shows all levels.</summary>
    [ObservableProperty]
    public partial int SavedCardLevelIndex { get; set; }

    /// <summary>Selected kind filter. The first option shows all kinds.</summary>
    [ObservableProperty]
    public partial int SavedCardKindIndex { get; set; }

    /// <summary>Cards matching the current saved-card filters.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasNoMatchingSavedCards))]
    public partial IReadOnlyList<PinCard> VisibleSavedCards { get; private set; } = [];

    /// <summary>Whether the filters exclude all saved cards.</summary>
    public bool HasNoMatchingSavedCards => HasSavedCards && VisibleSavedCards.Count == 0;

    partial void OnSavedCardLevelIndexChanged(int value) => ApplySavedCardFilters(SelectedSavedCard?.Id);
    partial void OnSavedCardKindIndexChanged(int value) => ApplySavedCardFilters(SelectedSavedCard?.Id);

    [RelayCommand]
    private void ResetSavedCardFilters()
    {
        SavedCardLevelIndex = 0;
        SavedCardKindIndex = 0;
    }

    internal static string? SavedCardLevel(string? level) => LearningCard.CefrLevels
        .FirstOrDefault(item => string.Equals(item, level?.Trim(), StringComparison.OrdinalIgnoreCase));

    private void ApplySavedCardFilters(Guid? selectedId)
    {
        var kind = SavedCardKindIndex switch { 1 => "word", 2 => "phrase", 3 => "sentence", _ => null };
        var level = SavedCardLevelIndex;
        VisibleSavedCards = SavedCards.Where(card =>
            (kind is null || card.Kind == kind) &&
            (level <= 0 || (level <= LearningCard.CefrLevels.Count
                ? SavedCardLevel(card.Level) == LearningCard.CefrLevels[level - 1]
                : SavedCardLevel(card.Level) is null))).ToArray();
        SelectedSavedCard = VisibleSavedCards.FirstOrDefault(card => card.Id == selectedId) ?? VisibleSavedCards.FirstOrDefault();
    }

    /// <summary>Card currently displayed in the saved-card preview.</summary>
    [ObservableProperty]
    public partial PinCard? SelectedSavedCard { get; set; }

    internal PinCard DraftFromSuggestion(LearningCardItemViewModel suggestion) => new(Guid.NewGuid(), suggestion.Card.Quote)
    {
        Kind = suggestion.Card.Kind,
        DictionaryForm = suggestion.Card.DictionaryForm,
        Vocabulary = suggestion.Card.Vocabulary,
        Meaning = suggestion.Card.Meaning,
        Usage = suggestion.Card.Usage,
        Pattern = suggestion.Card.Pattern,
        Example = suggestion.Card.Example,
        Level = suggestion.Card.CefrLevel,
        SourceIds = suggestion.SourceIds,
    };

    private LearningCardItemViewModel CreateSuggestion(LearningCard card, Dialogue[] sources, AudioClip? retainedAudio = null)
    {
        var keys = SuggestionKeys(card.Kind, card.Quote, card.DictionaryForm, sources.Select(dialogue => dialogue.Id));
        return new LearningCardItemViewModel(card, sources, retainedAudio, keys.Any(savedSuggestionKeys.Contains));
    }

    private static IEnumerable<SuggestionKey> SuggestionKeys(PinCard card) =>
        SuggestionKeys(card.Kind, card.Text, card.DictionaryForm, card.SourceIds);

    private static IEnumerable<SuggestionKey> SuggestionKeys(string kind, string text, string? dictionaryForm, IEnumerable<Guid> sourceIds)
    {
        var normalized = Normalize(text);
        if (kind == "word")
        {
            yield return new(kind, normalized, "");
            var headword = string.IsNullOrWhiteSpace(dictionaryForm) ? normalized : Normalize(dictionaryForm);
            if (headword != normalized)
                yield return new(kind, headword, "");
        }
        else
        {
            yield return new(kind, normalized, string.Join(',', sourceIds));
        }

        static string Normalize(string value) => string.Join(' ', value.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries))
            .Normalize().ToUpperInvariant();
    }

    internal string SourceStatus(PinCard card)
    {
        if (card.SourceIds.Count == 0)
            return NootBook.Desktop.Services.UiStrings.Get("UiNoSource");

        var source = ResolveCardSource(card);
        return source is null ? NootBook.Desktop.Services.UiStrings.Get("UiStaleSource") : string.Join(" ", source.Select(dialogue => dialogue.OriginalText));
    }

    internal bool HasCurrentSource(PinCard card) => ResolveCardSource(card) is not null;

    private Dialogue[]? ResolveCardSource(PinCard card) => ResolveCardSource(Snapshot, card);

    private static Dialogue[]? ResolveCardSource(Notebook notebook, PinCard card)
    {
        var first = notebook.Dialogues.ToList().FindIndex(dialogue => dialogue.Id == card.SourceIds.FirstOrDefault());
        if (first < 0)
            return null;
        var sources = notebook.Dialogues.Skip(first).Take(card.SourceIds.Count).ToArray();
        return sources.Select(dialogue => dialogue.Id).SequenceEqual(card.SourceIds) &&
            card.SourceFingerprint == LearningCardSources.Fingerprint(sources) ? sources : null;
    }

    internal void GoToSavedSource(PinCard card)
    {
        if (HasCurrentSource(card))
            NavigateToExpressionSource(card.SourceIds[0]);
    }

    internal void PlaySavedSource(PinCard card)
    {
        if (card.Audio is { } audio)
            PlayAudio(audio);
        else if (ResolveCardSource(card) is { Length: 1 } source)
            PlayAudio(source[0].Audio);
    }

    internal bool HasSavedAudio(PinCard card) => card.Audio is not null ||
        ResolveCardSource(card) is { Length: 1 } source && source[0].Audio is not null;

    internal Task<LearningNote?> LoadCardNoteAsync(PinCard card) => learning is null
        ? Task.FromResult<LearningNote?>(null)
        : Task.Run(() => learning.LoadCardNoteAsync(Snapshot.NotebookId, card.Id));

    internal Task SaveCardNoteAsync(PinCard card, string note) => learning is null
        ? Task.CompletedTask
        : Task.Run(() => learning.SaveCardNoteAsync(Snapshot.NotebookId, card.Id, note));

    internal Task SetCardPinnedAsync(PinCard card, bool pinned) => learning is null
        ? Task.CompletedTask
        : Task.Run(() => learning.SetCardPinnedAsync(Snapshot.NotebookId, card.Id, pinned));

    internal Task<IReadOnlyDictionary<Guid, LearningNote>> LoadCardNotesAsync() =>
        Task.Run(() => learning!.LoadCardNotesAsync(Snapshot.NotebookId));

    internal Task MergeCardNotesAsync(IReadOnlyDictionary<Guid, string> selected,
        IReadOnlyDictionary<Guid, LearningNote> expected) =>
        Task.Run(() => learning!.MergeCardNotesAsync(Snapshot.NotebookId, selected, expected));

    internal async Task<bool> SavePinCardAsync(PinCard card, bool verifySource, bool fromSuggestion = false)
    {
        var saved = await CommitEditAsync(current =>
        {
            card.EnsureValid();
            if (fromSuggestion)
            {
                var savedKeys = GetSavedCards(current).SelectMany(SuggestionKeys).ToHashSet();
                if (SuggestionKeys(card).Any(savedKeys.Contains))
                    throw new UiException("UiSuggestionAlreadySaved");
            }
            if (card.SourceIds.Count > 0 && verifySource)
            {
                var source = current.Dialogues.SkipWhile(dialogue => dialogue.Id != card.SourceIds[0])
                    .Take(card.SourceIds.Count).ToArray();
                if (!source.Select(dialogue => dialogue.Id).SequenceEqual(card.SourceIds) ||
                    !LearningCardSources.MatchesQuote(card.Text, source.Select(dialogue => dialogue.OriginalText).ToArray()))
                    throw new UiException("UiCardQuoteMismatch");
                card = card with { SourceFingerprint = LearningCardSources.Fingerprint(source) };
            }
            return current with
            {
                PinCards = current.PinCards.Any(item => item.Id == card.Id)
                    ? current.PinCards.Select(item => item.Id == card.Id ? card : item).ToArray()
                    : [.. current.PinCards, card],
                Expressions = current.Expressions.Where(entry => entry.Id != card.Id).ToArray(),
            };
        }, UiStrings.Get("UiSuggestionSaved"), UiStrings.Get("UiSuggestionSaveFailed"));
        if (saved)
        {
            SelectSavedCard(card.Id);
            if (!fromSuggestion)
                SelectedTab = PinCardsTabIndex;
        }
        return saved;
    }

    internal Task<bool> DeletePinCardAsync(PinCard card) => CommitEditAsync(current => current with
    {
        PinCards = current.PinCards.Where(item => item.Id != card.Id).ToArray(),
        Sources = current.Sources.Select(source => source with { CardIds = source.CardIds?.Where(id => id != card.Id).ToArray() })
            .Where(source => source.DialogueOrigins.Count > 0 || source.CardIds is { Count: > 0 }).ToArray(),
        Expressions = current.Expressions.Where(entry => entry.Id != card.Id).ToArray(),
    }, UiStrings.Get("UiCardDeleted"), UiStrings.Get("UiEditDeleteCardFailed"));

    internal async Task AdoptSuggestionsAsync(IReadOnlyList<LearningCardItemViewModel> suggestions)
    {
        if (suggestions.Count == 0)
            return;
        var drafts = suggestions.Select(suggestion => DraftFromSuggestion(suggestion) with
        {
            SourceFingerprint = suggestion.Card.SourceFingerprint,
        }).ToArray();
        if (drafts.All(card => SuggestionKeys(card).Any(savedSuggestionKeys.Contains)))
        {
            Message = UiStrings.Get("UiSuggestionsAlreadySaved");
            return;
        }

        var added = new List<PinCard>();
        if (await CommitEditAsync(current =>
        {
            var savedKeys = GetSavedCards(current).SelectMany(SuggestionKeys).ToHashSet();
            foreach (var card in drafts)
            {
                var keys = SuggestionKeys(card).ToArray();
                if (keys.Any(savedKeys.Contains) || ResolveCardSource(current, card) is null)
                    continue;
                card.EnsureValid();
                savedKeys.UnionWith(keys);
                added.Add(card);
            }

            if (added.Count == 0)
                throw new UiException("UiSuggestionsNothingToAdd");
            return current with { PinCards = [.. current.PinCards, .. added] };
        }, UiStrings.Get("UiSuggestionAdopted"), UiStrings.Get("UiSuggestionAdoptFailed")))
        {
            SelectSavedCard(added[0].Id);
            Message = drafts.Length == added.Count ? string.Format(UiStrings.Get("UiSuggestionsAdded"), added.Count)
                : string.Format(UiStrings.Get("UiSuggestionsAddedAndSkipped"), added.Count, drafts.Length - added.Count);
        }
    }

    private void SelectSavedCard(Guid id)
    {
        if (!VisibleSavedCards.Any(item => item.Id == id))
            ResetSavedCardFilters();
        SelectedSavedCard = VisibleSavedCards.First(item => item.Id == id);
    }

    internal void OpenStudyCard(Guid id)
    {
        if (!SavedCards.Any(card => card.Id == id))
            return;

        SelectSavedCard(id);
        SelectedTab = PinCardsTabIndex;
    }

    internal Task<bool> IgnoreSuggestionAsync(LearningCardItemViewModel suggestion) =>
        CommitEditAsync(current => current.DismissExpression(new(suggestion.SourceId, suggestion.Card.Quote)),
            UiStrings.Get("UiSuggestionIgnored"), UiStrings.Get("UiSuggestionIgnoreFailed"));
}
