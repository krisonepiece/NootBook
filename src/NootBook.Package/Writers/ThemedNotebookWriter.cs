using NootBook.Application.Analysis;
using NootBook.Application.Common;
using NootBook.Domain.Dialogues;
using NootBook.Domain.Media;
using NootBook.Domain.Notebooks;
using NootBook.Package.Sqlite;

namespace NootBook.Package.Writers;

/// <summary>Creates a self-contained notebook from selected material and commits it to a new directory.</summary>
public sealed class ThemedNotebookWriter
{
    /// <summary>Copies compatible teaching content with fresh local IDs and stable provenance.</summary>
    public async Task WriteAsync(string title, IReadOnlyList<NotebookSelection> selections, string destination,
        CancellationToken token = default)
    {
        if (string.IsNullOrWhiteSpace(title) || selections.Count == 0)
            throw new ArgumentException("Enter a topic name and select at least one notebook.");
        var first = selections[0].Notebook;
        if (selections.Any(item => !string.Equals(item.Notebook.SourceLanguage, first.SourceLanguage, StringComparison.OrdinalIgnoreCase) ||
            !string.Equals(item.Notebook.TargetLanguage, first.TargetLanguage, StringComparison.OrdinalIgnoreCase)))
            throw new InvalidDataException("Notebooks in the same collection must use the same source and translation languages.");

        destination = Path.GetFullPath(destination);
        var staging = destination + $".{Guid.NewGuid():N}.tmp";
        Directory.CreateDirectory(staging);
        try
        {
            var dialogues = new List<Dialogue>();
            var cards = new List<PinCard>();
            var sources = new List<NotebookSource>();
            var explanations = new Dictionary<Guid, string>();
            foreach (var selection in selections)
            {
                var notebook = selection.Notebook;
                var selected = selection.DialogueIds?.ToHashSet();
                var originals = notebook.Dialogues.Where(line => selected is null || selected.Contains(line.Id)).ToArray();
                if (selected is not null && selected.Count != originals.Length)
                    throw new InvalidDataException("Some selected lines have changed. Select them again.");
                var copies = new Dictionary<Guid, Dialogue>();
                foreach (var line in originals)
                {
                    token.ThrowIfCancellationRequested();
                    var id = Guid.NewGuid();
                    var audio = line.Audio is { } clip ? await CopyAudioAsync(clip, id, selection.Directory, staging, token) : null;
                    var copy = line with { Id = id, Audio = audio, Analysis = line.Analysis is { } draft ? draft with { Cards = null } : null };
                    copies.Add(line.Id, copy);
                    dialogues.Add(copy);
                    if (notebook.FinalExplanations.TryGetValue(line.Id, out var explanation))
                        explanations.Add(id, explanation);
                }

                var sourceStart = sources.Count;
                var linked = new HashSet<Guid>();
                foreach (var origin in notebook.Sources)
                {
                    var links = origin.DialogueOrigins.Where(pair => copies.ContainsKey(pair.Key))
                        .ToDictionary(pair => copies[pair.Key].Id, pair => pair.Value);
                    linked.UnionWith(origin.DialogueOrigins.Keys);
                    var scoped = origin.DialogueOrigins.Keys.Where(copies.ContainsKey).Select(id => copies[id]).ToArray();
                    var originalSequence = scoped.SelectMany(line => line.SourceCueSequences).ToHashSet();
                    var translationSequence = scoped.SelectMany(line => line.TranslationCueSequences).ToHashSet();
                    sources.Add(origin with
                    {
                        Id = Guid.NewGuid(),
                        DialogueOrigins = links,
                        ReplacementOriginalCues = origin.ReplacementOriginalCues.Where(cue => originalSequence.Contains(cue.Sequence)).ToArray(),
                        ImportedTranslationCues = origin.ImportedTranslationCues.Where(cue => translationSequence.Contains(cue.Sequence)).ToArray(),
                        OriginalSubtitleFileName = null,
                        TranslationSubtitleFileName = null,
                    });
                }
                var standalone = originals.Where(line => !linked.Contains(line.Id)).ToArray();
                var remaining = standalone.ToDictionary(line => copies[line.Id].Id, line => new[] { line.Id });
                var rootOriginalSequence = standalone.SelectMany(line => line.SourceCueSequences).ToHashSet();
                var rootTranslationSequence = standalone.SelectMany(line => line.TranslationCueSequences).ToHashSet();
                sources.Add(new(Guid.NewGuid(), notebook.NotebookId, notebook.Title, notebook.Media, remaining)
                {
                    Kind = notebook.Kind,
                    MediaDetails = notebook.MediaDetails,
                    ReplacementOriginalCues = notebook.ReplacementOriginalCues.Where(cue => rootOriginalSequence.Contains(cue.Sequence)).ToArray(),
                    ImportedTranslationCues = notebook.ImportedTranslationCues.Where(cue => rootTranslationSequence.Contains(cue.Sequence)).ToArray(),
                });
                var cardCopies = new Dictionary<Guid, Guid>();

                foreach (var card in notebook.PinCards)
                {
                    if (selection.CardIds is not null && !selection.CardIds.Contains(card.Id) ||
                        card.SourceIds.Count == 0 && selected is not null && selection.CardIds is null ||
                        card.SourceIds.Any(id => !copies.ContainsKey(id)))
                        continue;
                    var span = card.SourceIds.Select(id => copies[id]).ToArray();
                    var originalSpan = originals.Where(line => card.SourceIds.Contains(line.Id)).ToArray();
                    var copyId = Guid.NewGuid();
                    cardCopies.Add(card.Id, copyId);
                    cards.Add(card with
                    {
                        Id = copyId,
                        SourceIds = span.Select(line => line.Id).ToArray(),
                        SourceFingerprint = span.Length > 0 && card.SourceFingerprint == LearningCardSources.Fingerprint(originalSpan)
                            ? LearningCardSources.Fingerprint(span) : null,
                        Audio = card.Audio is { } cardAudio
                            ? await CopyAudioAsync(cardAudio, copyId, selection.Directory, staging, token) : null,
                    });
                }
                var attributedCards = new HashSet<Guid>();
                for (var i = sourceStart; i < sources.Count - 1; i++)
                {
                    var source = sources[i];
                    var ids = (source.CardIds ?? []).Where(cardCopies.ContainsKey).Select(id => cardCopies[id]).ToArray();
                    attributedCards.UnionWith(ids);
                    sources[i] = source with { CardIds = ids };
                }
                sources[^1] = sources[^1] with { CardIds = cardCopies.Values.Where(id => !attributedCards.Contains(id)).ToArray() };
            }

            if (dialogues.Count == 0 && cards.Count == 0)
                throw new InvalidDataException("The selection contains no dialogue lines or study cards.");
            var result = new Notebook(Guid.NewGuid(), title.Trim(), first.SourceLanguage, first.TargetLanguage, dialogues, DateTimeOffset.UtcNow)
            {
                Kind = MediaKind.Mixed,
                Sources = sources.Where(source => source.DialogueOrigins.Count > 0 || source.CardIds is { Count: > 0 }).ToArray(),
                PinCards = cards, FinalExplanations = explanations,
            };
            await new SqliteNotebookRepository().SaveAsync(staging, result, token);
            token.ThrowIfCancellationRequested();
            Directory.Move(staging, destination);
        }
        finally
        {
            if (Directory.Exists(staging))
                Directory.Delete(staging, recursive: true);
        }
    }

    private static async Task<AudioClip> CopyAudioAsync(AudioClip clip, Guid id, string directory, string staging, CancellationToken token)
    {
        var root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(directory)) + Path.DirectorySeparatorChar;
        var input = Path.GetFullPath(Path.Combine(root, clip.Path));
        var extension = Path.GetExtension(input).ToLowerInvariant();
        if (Path.IsPathRooted(clip.Path) || !input.StartsWith(root, OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal) ||
            extension is not (".opus" or ".wav" or ".mp3"))
            throw new InvalidDataException("The source audio path is invalid.");
        var relative = $"audio/{id:N}{extension}";
        var target = Path.Combine(staging, relative);
        Directory.CreateDirectory(Path.GetDirectoryName(target)!);
        await using (var source = File.OpenRead(input))
        await using (var output = File.Create(target))
            await source.CopyToAsync(output, token);
        if (!string.Equals(await Sha256.OfFileAsync(target, token), clip.Sha256, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("The source audio does not match the notebook metadata.");
        return clip with { Path = relative };
    }
}

/// <summary>One source notebook and the dialogue IDs to copy, or all content when IDs are omitted.</summary>
public sealed record NotebookSelection(Notebook Notebook, string Directory, IReadOnlyCollection<Guid>? DialogueIds = null,
    IReadOnlySet<Guid>? CardIds = null);
