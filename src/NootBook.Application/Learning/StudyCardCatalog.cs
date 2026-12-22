using NootBook.Application.Analysis;
using NootBook.Application.Library;
using NootBook.Application.Persistence;
using NootBook.Domain.Dialogues;
using NootBook.Domain.Notebooks;

namespace NootBook.Application.Learning;

/// <summary>Reads the saved cards in registered notebooks for personal pins, practice, and review.</summary>
public sealed class StudyCardCatalog(INotebookRepository notebooks)
{
    /// <summary>
    /// Lists cards with their source and current notebook revision. A superseded version only adds the cards that no newer
    /// version on the shelf has, or had when it was installed: those the user deleted.
    /// </summary>
    public async Task<IReadOnlyList<StudyCardEntry>> ListAsync(IEnumerable<LibraryEntry> library,
        CancellationToken cancellationToken = default)
    {
        var cards = new List<StudyCardEntry>();
        var listed = new HashSet<(Guid, Guid)>();
        foreach (var entry in library.DistinctBy(item => item.Directory, StringComparer.OrdinalIgnoreCase)
                     .OrderBy(item => item.SupersededAt is not null).ThenByDescending(item => item.SupersededAt))
        {
            cancellationToken.ThrowIfCancellationRequested();
            Notebook? notebook = null;
            try
            {
                notebook = await notebooks.LoadAsync(entry.Directory, cancellationToken);
            }
            catch (Exception exception) when (entry.SupersededAt is not null && exception is not OperationCanceledException)
            {
                // A damaged old copy must not take the current notebooks down with it.
            }
            if (notebook is not null && notebook.NotebookId == entry.NotebookId)
            {
                var found = ReadCards(entry, notebook)
                    .Where(card => entry.SupersededAt is null || !listed.Contains((card.NotebookId, card.ItemId))).ToArray();
                cards.AddRange(found);
                listed.UnionWith(found.Select(card => (card.NotebookId, card.ItemId)));
            }
            listed.UnionWith((entry.InstalledCardIds ?? []).Select(id => (entry.NotebookId, id)));
        }

        return cards.OrderBy(card => card.Title, StringComparer.OrdinalIgnoreCase)
            .ThenBy(card => card.StartMs).ToArray();
    }

    private static IEnumerable<StudyCardEntry> ReadCards(LibraryEntry entry, Notebook notebook)
    {
        var lines = notebook.Dialogues.ToDictionary(line => line.Id);
        var origins = new Dictionary<Guid, string>();
        var mediaSources = new Dictionary<Guid, Guid>();
        foreach (var source in notebook.Sources)
        {
            foreach (var id in source.DialogueOrigins.Keys)
            {
                origins.TryAdd(id, source.Title);
                mediaSources.TryAdd(id, source.Id);
            }
            foreach (var id in source.CardIds ?? [])
                origins.TryAdd(id, source.Title);
        }

        var saved = notebook.PinCards.Select(card => card.Id).ToHashSet();
        var expressions = notebook.Expressions.Where(expression => !saved.Contains(expression.Id))
            .Select(expression => new PinCard(expression.Id, expression.Quote)
            {
                Meaning = expression.Meaning,
                SourceIds = [expression.DialogueId],
            });

        foreach (var card in notebook.PinCards.Concat(expressions))
        {
            var span = card.SourceIds.Select(id => lines.GetValueOrDefault(id)).OfType<Dialogue>().ToArray();
            var line = span.FirstOrDefault();
            var audio = card.Audio?.Path ?? (span.Length == 1 && (card.SourceFingerprint is null
                ? LearningCardSources.MatchesQuote(card.Text, [span[0].OriginalText])
                : card.SourceFingerprint == LearningCardSources.Fingerprint(span)) ? line?.Audio?.Path : null);
            if (audio is null && line is not null && card.SourceFingerprint is not null)
                audio = line.Analysis?.Cards?.FirstOrDefault(suggestion => suggestion.Quote == card.Text &&
                    suggestion.SourceFingerprint == card.SourceFingerprint)?.Audio?.Path;

            var source = origins.GetValueOrDefault(card.Id) ?? origins.GetValueOrDefault(line?.Id ?? Guid.Empty) ?? entry.Title;
            var matchesSource = span.Length > 0 && span.Length == card.SourceIds.Count &&
                (card.SourceFingerprint is null
                    ? LearningCardSources.MatchesQuote(card.Text, span.Select(d => d.OriginalText).ToArray())
                    : card.SourceFingerprint == LearningCardSources.Fingerprint(span));
            yield return new(entry.Directory, notebook.NotebookId, entry.Title, source, card.Id, card.Text,
                card.Meaning ?? "", card.Example, audio, line?.Range.StartMs, entry.Category ?? "", notebook.Revision)
            {
                Card = card,
                SourceText = matchesSource ? string.Join(' ', span.Select(d => d.OriginalText)) : null,
                EndMs = matchesSource ? span.Max(d => d.Range.EndMs) : null,
                SourceTranslation = matchesSource && span.Any(d => !string.IsNullOrWhiteSpace(d.Translation))
                    ? string.Join(' ', span.Select(d => d.Translation?.Trim()).Where(text => !string.IsNullOrEmpty(text))) : null,
                MediaSourceId = line is null ? null : mediaSources.GetValueOrDefault(line.Id),
            };
        }
    }
}

/// <summary>A saved card and the source information required by study pages.</summary>
public sealed record StudyCardEntry(string Directory, Guid NotebookId, string Title, string Source, Guid ItemId,
    string Text, string Explanation, string? Example, string? AudioPath, long? StartMs, string Category, long Revision)
{
    /// <summary>Complete saved content for inline reading in the personal collection.</summary>
    public PinCard? Card { get; init; }

    /// <summary>Current subtitle text only while it still matches the card's saved source.</summary>
    public string? SourceText { get; init; }

    /// <summary>Explicit source identity when this entry represents a marked sentence.</summary>
    public Guid? VideoSourceId { get; init; }

    /// <summary>Translation subtitles of the source span, only while the span still matches the card.</summary>
    public string? SourceTranslation { get; init; }

    /// <summary>End of the matching subtitle span, used to cut audio from linked media when no clip was saved.</summary>
    public long? EndMs { get; init; }

    /// <summary>Notebook source that holds the first subtitle line; <see cref="Guid.Empty"/> for a single-source notebook.</summary>
    public Guid? MediaSourceId { get; init; }

    /// <summary>Local media linked on this device, resolved by the desktop app. Never stored in notebooks.</summary>
    public string? MediaPath { get; init; }
}
