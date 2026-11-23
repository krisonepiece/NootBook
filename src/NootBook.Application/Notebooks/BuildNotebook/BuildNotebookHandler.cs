using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using NootBook.Application.Analysis;
using NootBook.Application.Common;
using NootBook.Application.Media;
using NootBook.Application.Persistence;
using NootBook.Application.Subtitles;
using NootBook.Domain.Common;
using NootBook.Domain.Dialogues;
using NootBook.Domain.Media;
using NootBook.Domain.Notebooks;
using NootBook.Domain.Subtitles;

namespace NootBook.Application.Notebooks.BuildNotebook;

/// <summary>
/// BuildNotebook use case: subtitles → offset + alignment → optional batched AI analysis → audio slicing → committed notebook.
/// Every batch and clip is checkpointed as soon as it succeeds, so a failed or cancelled run resumes without
/// re-sending completed analysis requests or re-cutting verified clips.
/// </summary>
public sealed partial class BuildNotebookHandler(
    ISubtitleParser parser,
    IAiSubtitleAnalyzer? analyzer,
    IWorkStore store,
    INotebookRepository notebooks,
    IMediaProbe probe,
    IAudioClipExtractor extractor)
{
    private const int ContextSize = LearningCard.MaxFollowingCues;
    private const int ClipDurationToleranceMs = 100;

    /// <summary>Creates a local notebook without a subtitle build or provider call.</summary>
    public async Task<Notebook> CreateEmptyAsync(string directory, string title, string sourceLanguage, string targetLanguage,
        CancellationToken cancellationToken = default, MediaKind kind = MediaKind.Video, NotebookMediaDetails? mediaDetails = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(title);
        if (!Enum.IsDefined(kind))
            throw new ArgumentOutOfRangeException(nameof(kind));
        sourceLanguage = LanguageTag.Normalize(sourceLanguage);
        targetLanguage = LanguageTag.Normalize(targetLanguage);
        mediaDetails = NotebookMediaDetails.Normalize(kind, mediaDetails);
        Directory.CreateDirectory(directory);
        await using var workLock = Lock(directory);
        if (await notebooks.LoadAsync(directory, cancellationToken) is not null ||
            await store.LoadAsync(directory, cancellationToken) is not null)
            throw new IOException("This folder already contains a notebook or an unfinished job. Choose a different folder.");

        var notebook = new Notebook(Guid.NewGuid(), title.Trim(), sourceLanguage, targetLanguage, [], DateTimeOffset.UtcNow)
        {
            Kind = kind,
            MediaDetails = mediaDetails,
        };
        await notebooks.SaveAsync(directory, notebook, cancellationToken);
        return notebook;
    }

    /// <summary>Links media and cuts audio using the committed subtitle timeline without invoking the analyzer.</summary>
    public async Task<BuildNotebookResult> AttachMediaAsync(string directory, string mediaPath, long expectedRevision,
        Action<string>? progress = null, CancellationToken cancellationToken = default, int? paddingMs = null)
    {
        await using var workLock = Lock(directory);
        var notebook = await notebooks.LoadAsync(directory, cancellationToken)
            ?? throw new FileNotFoundException("The saved notebook was not found.");
        if (notebook.Revision != expectedRevision)
        {
            throw new IOException("The notebook changed in another window. Reopen it before extracting audio.");
        }
        if (notebook.Sources.Count > 1)
            throw new InvalidOperationException("Export one source first, then attach local media to it.");

        var state = await store.LoadAsync(directory, cancellationToken);
        var request = (state?.Request ?? new BuildNotebookRequest(
            new SubtitleInput(Path.Combine(directory, "source.srt"), notebook.SourceLanguage), null, notebook.Title, directory)
        {
            ExplanationLanguage = notebook.TargetLanguage,
        }) with { WorkDirectory = directory, MediaPath = Path.GetFullPath(mediaPath), MediaKind = notebook.Kind };
        request = (paddingMs is { } padding ? request with { PaddingMs = padding } : request).Normalize();
        var clipState = state ?? new WorkState { NotebookId = notebook.NotebookId, Request = request };
        var sources = notebook.Dialogues.ToArray();
        var dialogues = sources.ToArray();
        var media = (await PrepareMediaAsync(request, sources, progress, cancellationToken))!;
        var cached = await ExtractAudioAsync(request, clipState, media, sources, 0, dialogues, progress, cancellationToken, state is not null);
        var attachedMedia = new MediaItem(MediaId(notebook.NotebookId), notebook.Title, request.MediaKind, media.Info.DurationMs, media.Sha256);
        var updated = notebook with
        {
            Dialogues = dialogues,
            Media = attachedMedia,
            Sources = notebook.Sources.Select(source => source with { Media = attachedMedia }).ToArray(),
            Revision = checked(notebook.Revision + 1),
        };
        var summary = Summarize(dialogues, notebook.AnalysisProvider, 0, 0, cached);
        if (state is not null)
        {
            state.Request = request;
            await store.SaveAsync(directory, state, cancellationToken);
        }
        await notebooks.SaveAsync(directory, updated, cancellationToken);
        await store.WriteNotebookAsync(directory, updated, summary, cancellationToken);
        return new(updated, summary);
    }

    /// <summary>Recuts one source clip without changing subtitle timing or invoking AI.</summary>
    public async Task<Notebook> AdjustAudioAsync(string directory, Guid dialogueId, int followingCues,
        long startMs, long endMs, long expectedRevision, CancellationToken cancellationToken = default)
    {
        await using var workLock = Lock(directory);
        var (notebook, state, request, all, index, sources, media, range) =
            await PrepareAudioAdjustmentAsync(directory, dialogueId, followingCues, startMs, endMs, expectedRevision, cancellationToken);
        var id = followingCues == 0 ? dialogueId : StableId($"card-audio:{dialogueId}:{followingCues}");
        var sourceRange = new TimeRange(sources[0].Start, sources.Max(d => d.End));
        state.AudioRanges[id] = new(AudioRangeFingerprint(media, sourceRange), range.StartMs, range.EndMs);
        var (clip, _) = await ExtractClipAsync(request, state, media, id, sourceRange, cancellationToken, false);
        var dialogue = all[index];
        if (followingCues == 0)
            dialogue = dialogue.WithAudio(clip);
        else if (dialogue.Analysis is { Cards: { } cards } analysis)
            dialogue = dialogue.WithAnalysis(analysis with { Cards = cards.Select(c => c.FollowingCues == followingCues
                ? c with { Audio = clip } : c).ToArray() });
        all[index] = dialogue;
        var updated = notebook with { Dialogues = all, Revision = checked(notebook.Revision + 1) };
        await store.SaveAsync(directory, state, cancellationToken);
        await notebooks.SaveAsync(directory, updated, cancellationToken);
        return updated;
    }

    /// <summary>Creates a disposable preview without changing the notebook, clip cache or saved ranges.</summary>
    public async Task<ExtractedAudio> PreviewAudioAsync(string directory, Guid dialogueId, int followingCues,
        long startMs, long endMs, long expectedRevision, CancellationToken cancellationToken = default)
    {
        await using var workLock = Lock(directory);
        var (_, _, request, _, _, _, _, range) = await PrepareAudioAdjustmentAsync(
            directory, dialogueId, followingCues, startMs, endMs, expectedRevision, cancellationToken);
        var output = Path.Combine(Path.GetTempPath(), $"nootbook-preview-{Guid.NewGuid():N}.{request.AudioFormat.ToString().ToLowerInvariant()}");
        try
        {
            var clip = await extractor.ExtractAsync(new AudioClipRequest(request.MediaPath!, range,
                request.AudioTrack, request.AudioFormat, output), cancellationToken);
            if (Math.Abs(clip.DurationMs - range.Duration.TotalMilliseconds) > ClipDurationToleranceMs)
                throw new InvalidDataException("Preview failed duration validation.");
            return clip;
        }
        catch
        {
            File.Delete(output);
            throw;
        }
    }

    private async Task<(Notebook Notebook, WorkState State, BuildNotebookRequest Request, Dialogue[] All,
        int Index, Dialogue[] Sources, PreparedMedia Media, TimeRange Range)> PrepareAudioAdjustmentAsync(
        string directory, Guid dialogueId, int followingCues, long startMs, long endMs, long expectedRevision,
        CancellationToken cancellationToken)
    {
        var notebook = await notebooks.LoadAsync(directory, cancellationToken)
            ?? throw new FileNotFoundException("The saved notebook was not found.");
        if (notebook.Revision != expectedRevision)
            throw new IOException("The notebook changed. Reopen it before adjusting audio.");
        var state = await store.LoadAsync(directory, cancellationToken)
            ?? throw new InvalidOperationException("Original media is required. Attach local media first.");
        var request = state.Request ?? throw new InvalidOperationException("Attach local media first.");
        if (!File.Exists(request.MediaPath))
            throw new FileNotFoundException("Original media is missing. Attach local media again.");
        var all = notebook.Dialogues.ToArray();
        var index = Array.FindIndex(all, d => d.Id == dialogueId);
        if (index < 0 || followingCues < 0 || followingCues > LearningCard.MaxFollowingCues || index + followingCues >= all.Length)
            throw new InvalidDataException("Invalid audio source span.");
        if (followingCues > 0 && !((all[index].Analysis?.Cards ?? []).Any(c =>
            c.FollowingCues == followingCues && LearningCardSources.Resolve(all, index, c) is not null)))
            throw new InvalidDataException("The audio card source is no longer valid.");
        var sources = all.Skip(index).Take(followingCues + 1).ToArray();
        var media = (await PrepareMediaAsync(request, sources, null, cancellationToken))!;
        if (notebook.Media?.Sha256 != media.Sha256)
            throw new InvalidDataException("Original media has changed. Attach the correct media before adjusting audio.");
        var range = TimeRange.FromMilliseconds(startMs, endMs);
        if (endMs > media.Info.DurationMs)
            throw new InvalidDataException("Audio range exceeds the media duration.");
        return (notebook, state, request, all, index, sources, media, range);
    }

    private static string AudioRangeFingerprint(PreparedMedia media, TimeRange range) =>
        $"{media.Sha256}|{range.StartMs}|{range.EndMs}";

    /// <summary>Imports and saves a notebook and its resumable request before invoking any analyzer or media tool.</summary>
    public async Task<Notebook> PrepareAsync(BuildNotebookRequest request, CancellationToken cancellationToken = default,
        (Guid Id, long Revision)? expectedEmptyNotebook = null, string? generatedSource = null)
    {
        request = request.Normalize();
        Directory.CreateDirectory(request.WorkDirectory);
        await using var workLock = Lock(request.WorkDirectory);
        var previous = await notebooks.LoadAsync(request.WorkDirectory, cancellationToken);
        var existingState = await store.LoadAsync(request.WorkDirectory, cancellationToken);
        if (expectedEmptyNotebook is { } expected && (previous is not { Dialogues.Count: 0 } ||
            previous.NotebookId != expected.Id || previous.Revision != expected.Revision ||
            existingState is not null && (existingState.NotebookId != expected.Id || existingState.Request is not null)))
            throw new IOException("The notebook changed before the subtitle import. Reopen the notebook and try again.");
        if (generatedSource is not null && expectedEmptyNotebook is null && (previous is not null || existingState is not null))
            throw new IOException("This folder already contains a notebook or an unfinished job. Choose a different folder.");

        var generatedFileCreated = false;
        var jobWriteStarted = false;
        try
        {
            if (generatedSource is not null)
            {
                cancellationToken.ThrowIfCancellationRequested();
                Directory.CreateDirectory(Path.GetDirectoryName(request.Source.Path)!);
                await using var file = File.Open(request.Source.Path, FileMode.CreateNew, FileAccess.Write);
                generatedFileCreated = true;
                await using var writer = new StreamWriter(file);
                await writer.WriteAsync(generatedSource.AsMemory(), cancellationToken);
            }

            return await CommitPreparationAsync();
        }
        finally
        {
            if (generatedFileCreated && !jobWriteStarted)
                File.Delete(request.Source.Path);
        }

        async Task<Notebook> CommitPreparationAsync()
        {
            var addingSubtitles = previous is { Dialogues.Count: 0 } &&
                (existingState is null || existingState.NotebookId == previous.NotebookId);
            var state = existingState ?? (previous is null ? new WorkState() :
                new WorkState { NotebookId = previous.NotebookId, CreatedAt = previous.CreatedAt });
            var dialogues = await LoadDialoguesAsync(request, previous, cancellationToken);
            _ = SelectRange(request, dialogues);
            if (state.Request is { } previousRequest &&
                (request with { BatchSize = previousRequest.BatchSize, MaxPromptTokens = previousRequest.MaxPromptTokens }) == previousRequest)
            {
                request = previousRequest;
            }

            state.Request = request;
            cancellationToken.ThrowIfCancellationRequested();
            jobWriteStarted = true;
            var commitToken = generatedSource is not null || expectedEmptyNotebook is not null
                ? CancellationToken.None : cancellationToken;
            await store.SaveAsync(request.WorkDirectory, state, commitToken);
            if (previous is null)
            {
                var initial = new Notebook(state.NotebookId, request.Title, request.Source.Language, request.ExplanationLanguage,
                    dialogues, state.CreatedAt) { Kind = request.MediaKind, MediaDetails = request.MediaDetails };
                await notebooks.SaveAsync(request.WorkDirectory, initial, commitToken);
                return initial;
            }
            if (addingSubtitles)
            {
                previous = previous with
                {
                    Dialogues = dialogues,
                    SourceLanguage = request.Source.Language,
                    TargetLanguage = request.ExplanationLanguage,
                    Revision = checked(previous.Revision + 1),
                };
                await notebooks.SaveAsync(request.WorkDirectory, previous, commitToken);
            }
            return previous;
        }
    }

    /// <summary>Updates the local work request after the player verifies a moved copy of its media.</summary>
    public async Task RelinkMediaPathAsync(string directory, string previousPath, string newPath, CancellationToken cancellationToken = default)
    {
        directory = Path.GetFullPath(directory);
        await using var workLock = Lock(directory);
        var state = await store.LoadAsync(directory, cancellationToken);
        if (state?.Request.MediaPath is not { } current ||
            !string.Equals(Path.GetFullPath(current), Path.GetFullPath(previousPath),
                OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal))
            return;
        state.Request = state.Request with { MediaPath = Path.GetFullPath(newPath) };
        await store.SaveAsync(directory, state, cancellationToken);
    }

    /// <summary>Runs or resumes a build in <see cref="BuildNotebookRequest.WorkDirectory"/>.</summary>
    /// <param name="request">Build input.</param>
    /// <param name="progress">Optional progress messages.</param>
    /// <param name="cancellationToken">Stops after the current step; completed work is kept.</param>
    /// <param name="analysisProgress">Receives the batch input before analysis and the result after checkpointing.</param>
    /// <exception cref="IOException">Another process holds the work directory lock.</exception>
    public async Task<BuildNotebookResult> HandleAsync(
        BuildNotebookRequest request,
        Action<string>? progress = null,
        CancellationToken cancellationToken = default,
        Action<NotebookAnalysisBatchProgress>? analysisProgress = null)
    {
        request = request.Normalize();
        Directory.CreateDirectory(request.WorkDirectory);

        // Excludes a second writer for this work directory. The empty lock file is reusable.
        await using var workLock = Lock(request.WorkDirectory);

        var state = await store.LoadAsync(request.WorkDirectory, cancellationToken) ?? new WorkState();
        state.Request = request;
        state.Status = WorkStatus.Running;
        state.Error = null;
        state.AnalysisProvider = analyzer?.CacheKey;
        await store.SaveAsync(request.WorkDirectory, state, cancellationToken);

        try
        {
            var previous = await notebooks.LoadAsync(request.WorkDirectory, cancellationToken);
            var kind = previous?.Kind ?? request.MediaKind;
            var all = await LoadDialoguesAsync(request, previous, cancellationToken);
            var reviewCount = all.Count(d => d.RequiresReview);
            progress?.Invoke($"Alignment: {all.Length} dialogues; {reviewCount} require review.");

            var media = await PrepareMediaAsync(request, all, progress, cancellationToken);
            var (first, selected) = SelectRange(request, all);
            var previousById = previous?.Dialogues.ToDictionary(d => d.Id) ?? [];
            var batchCount = 0;
            var cachedBatches = 0;
            if (analyzer is not null)
            {
                var batches = PlanBatches(request, all, first, selected.Length, cancellationToken);
                batchCount = batches.Count;
                cachedBatches = await AnalyzeAsync(analyzer, request, state, all, first, selected, batches, progress, analysisProgress, cancellationToken);
            }
            else
            {
                for (var i = 0; i < selected.Length; i++)
                {
                    if (previousById.TryGetValue(selected[i].Id, out var old))
                        selected[i] = selected[i].WithDerivedDataFrom(old);
                }
            }

            var cachedClips = media is null ? 0 : await ExtractAudioAsync(request, state, media, all, first, selected, progress, cancellationToken);

            // A range rebuild updates only the selected dialogues; the others keep still-valid results from the last commit.
            var selectedById = selected.ToDictionary(d => d.Id);
            var dialogues = all.Select(d => selectedById.TryGetValue(d.Id, out var updated)
                ? updated
                : previousById.TryGetValue(d.Id, out var old) ? d.WithDerivedDataFrom(old) : d).ToArray();

            var notebook = new Notebook(
                state.NotebookId, request.Title, request.Source.Language, request.ExplanationLanguage, dialogues, state.CreatedAt)
            {
                Kind = kind,
                MediaDetails = previous is null ? request.MediaDetails : previous.MediaDetails,
                AnalysisProvider = analyzer?.CacheKey ?? previous?.AnalysisProvider ?? "none",
                DeletedDialogueIds = previous?.DeletedDialogueIds ?? [],
                ManualDialogueIds = previous?.ManualDialogueIds ?? [],
                Expressions = previous?.Expressions ?? [],
                DismissedExpressions = previous?.DismissedExpressions ?? [],
                FinalExplanations = previous?.FinalExplanations ?? new Dictionary<Guid, string>(),
                PinCards = previous?.PinCards ?? [],
                ImportedTranslationCues = previous?.ImportedTranslationCues ?? [],
                ImportedTranslationFileName = previous?.ImportedTranslationFileName,
                ReplacementOriginalCues = previous?.ReplacementOriginalCues ?? [],
                OriginalSubtitleFileName = previous?.OriginalSubtitleFileName,
                Sources = previous is not null && UsesCommittedOriginal(previous) ? previous.Sources : [],
                Revision = checked((previous?.Revision ?? 0) + 1),
                Media = media is null
                    ? previous?.Media
                    : new MediaItem(MediaId(state.NotebookId), request.Title, kind, media.Info.DurationMs, media.Sha256),
            };
            var summary = Summarize(selected, notebook.AnalysisProvider, batchCount, cachedBatches, cachedClips);
            await notebooks.SaveAsync(request.WorkDirectory, notebook, cancellationToken);
            await store.WriteNotebookAsync(request.WorkDirectory, notebook, summary, cancellationToken);

            state.Status = WorkStatus.Succeeded;
            await store.SaveAsync(request.WorkDirectory, state, cancellationToken);
            return new BuildNotebookResult(notebook, summary);
        }
        catch (Exception exception)
        {
            state.Status = exception is OperationCanceledException ? WorkStatus.Cancelled : WorkStatus.Failed;
            state.Error = exception.Message;

            // A cancelled token must not prevent saving the completed batches.
            try
            {
                await store.SaveAsync(request.WorkDirectory, state, CancellationToken.None);
            }
            catch (Exception saveError)
            {
                progress?.Invoke($"Could not persist final status: {saveError.Message}");
            }

            throw;
        }
    }

    private static FileStream Lock(string directory) =>
        new(Path.Combine(directory, WorkDirectoryLayout.Lock), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);

    private async Task<Dialogue[]> LoadDialoguesAsync(BuildNotebookRequest request, Notebook? previous, CancellationToken cancellationToken, bool persist = true)
    {
        if (previous is not null && UsesCommittedOriginal(previous))
        {
            // An accepted replacement is authoritative even when the first import file is no longer available.
            var committed = previous.Dialogues.Select(dialogue => dialogue.WithoutDerivedData()).ToArray();
            Dialogue.EnsureValid(committed);
            if (persist)
            {
                IReadOnlyList<SubtitleCue> legacyTranslations;
                try
                {
                    legacyTranslations = (await store.ReadSubtitleSourcesAsync(request.WorkDirectory, cancellationToken)).Translations;
                }
                catch (FileNotFoundException)
                {
                    legacyTranslations = [];
                }
                await store.WriteAlignmentAsync(request.WorkDirectory, committed, cancellationToken);
                var sourceCues = previous.ReplacementOriginalCues.Count > 0 ? previous.ReplacementOriginalCues
                    : previous.Sources is [var single] ? single.ReplacementOriginalCues : [];
                await store.WriteSubtitleSourcesAsync(request.WorkDirectory, sourceCues, legacyTranslations,
                    committed, cancellationToken);
            }
            return committed;
        }

        var original = (await ParseAsync(request.Source.Path, cancellationToken)).Select(c => c.Shift(request.Source.OffsetMs)).ToArray();
        var translations = request.Target is { } target
            ? (await ParseAsync(target.Path, cancellationToken)).Select(c => c.Shift(target.OffsetMs)).ToArray()
            : [];
        var aligned = request.AlignmentPath is null
            ? SubtitleAligner.Align(original, request.Target is null ? null : translations)
            : await store.ReadAlignmentAsync(request.AlignmentPath, cancellationToken);
        Dialogue.EnsureValid(aligned);
        aligned = previous?.ApplyEditsTo(aligned) ?? aligned;
        foreach (var dialogue in aligned)
        {
            dialogue.EnsureValid();
        }

        // Analysis/audio in a manual alignment file are untrusted and always recomputed.
        var dialogues = aligned.Select(d => d.WithoutDerivedData()).ToArray();
        if (persist)
        {
            await store.WriteAlignmentAsync(request.WorkDirectory, dialogues, cancellationToken);
            await store.WriteSubtitleSourcesAsync(request.WorkDirectory, original, translations, dialogues, cancellationToken);
        }
        return dialogues;
    }

    private static bool UsesCommittedOriginal(Notebook notebook) => notebook.ReplacementOriginalCues.Count > 0 ||
        notebook.Sources.Any(source => source.ReplacementOriginalCues.Count > 0);

    private async Task<IReadOnlyList<SubtitleCue>> ParseAsync(string path, CancellationToken cancellationToken)
    {
        // Strict UTF-8: legacy encodings fail instead of silently becoming U+FFFD.
        var strictUtf8 = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);
        return parser.Parse(strictUtf8.GetString(await File.ReadAllBytesAsync(path, cancellationToken)));
    }

    private async Task<PreparedMedia?> PrepareMediaAsync(
        BuildNotebookRequest request, Dialogue[] dialogues, Action<string>? progress, CancellationToken cancellationToken)
    {
        if (request.MediaPath is null)
        {
            return null;
        }

        var info = await probe.ProbeAsync(request.MediaPath, cancellationToken);
        if (info.AudioTrackCount <= request.AudioTrack)
        {
            throw new InvalidDataException("Selected audio track is missing.");
        }

        if (dialogues.Any(d => d.Range.EndMs > info.DurationMs))
        {
            throw new InvalidDataException("Subtitle extends beyond the media duration. Correct the offset/alignment first.");
        }

        progress?.Invoke("Hashing local media for resume validation...");
        return new PreparedMedia(info, await Sha256.OfFileAsync(request.MediaPath, cancellationToken));
    }

    private static (int First, Dialogue[] Selected) SelectRange(BuildNotebookRequest request, Dialogue[] all)
    {
        if (all.Length == 0 && request.From is null && request.To is null)
        {
            return (0, []);
        }

        var first = (request.From ?? 1) - 1;
        var last = request.To ?? all.Length;
        if (first < 0 || last > all.Length || first >= last)
        {
            throw new ArgumentException("Requested range is outside dialogue list (1-based inclusive).");
        }

        return (first, all[first..last]);
    }

    private async Task<int> AnalyzeAsync(
        IAiSubtitleAnalyzer analyzer,
        BuildNotebookRequest request,
        WorkState state,
        Dialogue[] all,
        int first,
        Dialogue[] selected,
        IReadOnlyList<PlannedBatch> batches,
        Action<string>? progress,
        Action<NotebookAnalysisBatchProgress>? analysisProgress,
        CancellationToken cancellationToken)
    {
        var batchCount = batches.Count;
        var cachedCount = 0;
        for (var index = 0; index < batchCount; index++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var (absolute, core, batch) = batches[index];
            var number = index + 1;
            var key = BatchKey(analyzer.CacheKey, batch);

            var cached = state.Analyses.TryGetValue(key, out var results);
            var update = new NotebookAnalysisBatchProgress(number, batchCount, absolute, batch, cached, all);
            analysisProgress?.Invoke(update);
            var info = new AnalysisBatchInfo(analyzer.CacheKey, core.ToDictionary(d => d.Id, d => Sha256.OfText(d.OriginalText)));
            Dialogue[] analyzed;
            try
            {
                if (!cached)
                {
                    results = await AnalyzeWithRetryAsync(analyzer, batch, core, number, batchCount, progress, cancellationToken);
                }

                AnalysisResultValidator.Validate(core.Select(d => d.Id).ToArray(), results);
                analyzed = BindBatch(results, all, absolute, core);
            }
            catch (AiExpressionValidationException exception)
            {
                AnalysisResultValidator.Validate(core.Select(d => d.Id).ToArray(), exception.Results);
                var sources = core.ToDictionary(dialogue => dialogue.Id, dialogue => dialogue.OriginalText);
                results = exception.Results.Select(result =>
                {
                    var source = sources[result.DialogueId];
                    var draft = result.Analysis;
                    var rejected = draft.Expressions.Concat((draft.Cards ?? []).Where(card => card.Kind != "sentence")
                        .Select(card => card.Quote)).Distinct(StringComparer.Ordinal)
                        .Where(quote => !LearningCardSources.MatchesQuote(quote, [source])).ToArray();
                    if (rejected.Length == 0)
                        return result;

                    var cards = (draft.Cards ?? []).Where(card => card.Kind == "sentence" ||
                        !rejected.Contains(card.Quote, StringComparer.Ordinal)).ToArray();
                    return result with
                    {
                        Analysis = draft with
                        {
                            Cards = cards,
                            Expressions = draft.Expressions.Except(rejected, StringComparer.Ordinal).ToArray(),
                            Explanation = string.Join("\n", cards.Select(card => card.Usage)),
                        },
                    };
                }).ToArray();
                AnalysisResultValidator.Validate(core.Select(d => d.Id).ToArray(), results);
                analyzed = BindBatch(results, all, absolute, core);
            }
            catch (InvalidDataException exception)
            {
                var origin = cached ? "cached result" : "new response";
                throw new InvalidDataException(
                    $"AI batch {number}/{batchCount} (lines {absolute + 1}–{absolute + core.Length}, {origin}) is invalid: {exception.Message}",
                    exception);
            }

            var metadataMissing = !state.AnalysisBatches.ContainsKey(key);
            if (!cached || metadataMissing)
            {
                state.Analyses[key] = results;
                state.AnalysisBatches[key] = info;
                await store.SaveAsync(request.WorkDirectory, state, cancellationToken);
            }

            if (cached)
            {
                cachedCount++;
            }

            analyzed.CopyTo(selected, absolute - first);
            analysisProgress?.Invoke(update with { Results = analyzed, SkippedSentences = results.Sum(r => r.SkippedSentenceCards) });
            progress?.Invoke($"Analysis {number}/{batchCount}{(cached ? " (cached)" : "")}");
        }

        return cachedCount;
    }

    private static async Task<IReadOnlyList<DialogueAnalysisResult>> AnalyzeWithRetryAsync(IAiSubtitleAnalyzer analyzer, SubtitleAnalysisBatch batch,
        Dialogue[] core, int number, int total, Action<string>? progress, CancellationToken cancellationToken)
    {
        using var activity = AiRequestActivity.Listen(progress is null ? null : message => progress($"AI batch {number}/{total}: {message}"));
        return await AnalyzeOrSplitAsync(analyzer, batch, number, total, progress, depth: 0, cancellationToken);
    }

    // Retries an invalid response once. A batch whose output was cut off, or that fails twice, is analyzed as two
    // halves, so one oversized or malformed response does not stop the whole run.
    private static async Task<IReadOnlyList<DialogueAnalysisResult>> AnalyzeOrSplitAsync(IAiSubtitleAnalyzer analyzer,
        SubtitleAnalysisBatch batch, int number, int total, Action<string>? progress, int depth, CancellationToken cancellationToken)
    {
        var ids = batch.Items.Select(item => item.DialogueId).ToArray();
        for (var attempt = 0; ; attempt++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                var results = await analyzer.AnalyzeAsync(batch, cancellationToken);
                AnalysisResultValidator.Validate(ids, results);
                return results;
            }
            catch (InvalidDataException exception) when (batch.Items.Count > 1 && depth < 4 &&
                (AiOutputLimit.IsTruncated(exception) || attempt == 1))
            {
                progress?.Invoke($"AI batch {number}/{total}: {(AiOutputLimit.IsTruncated(exception) ? "output limit reached" : "invalid response")}. Splitting {batch.Items.Count} lines into two requests.");
                var (first, second) = SplitBatch(batch);
                var left = await AnalyzeOrSplitAsync(analyzer, first, number, total, progress, depth + 1, cancellationToken);
                var right = await AnalyzeOrSplitAsync(analyzer, second, number, total, progress, depth + 1, cancellationToken);
                return [.. left, .. right];
            }
            catch (InvalidDataException exception) when (attempt == 0 && !AiOutputLimit.IsTruncated(exception))
            {
                progress?.Invoke($"AI batch {number}/{total} failed validation. Retrying once.");
            }
        }
    }

    private static (SubtitleAnalysisBatch First, SubtitleAnalysisBatch Second) SplitBatch(SubtitleAnalysisBatch batch)
    {
        var middle = batch.Items.Count / 2;
        var head = batch.Items.Take(middle).ToArray();
        var tail = batch.Items.Skip(middle).ToArray();
        static SubtitleContext Context(SubtitleAnalysisItem item) => new(item.OriginalText, item.Translation);
        var first = batch with
        {
            Items = head,
            After = tail.Select(Context).Concat(batch.After).Take(ContextSize).ToArray(),
        };
        var second = batch with
        {
            Items = tail,
            Before = batch.Before.Concat(head.Select(Context)).TakeLast(ContextSize).ToArray(),
        };
        return (first, second);
    }

    /// <summary>Restores successful batches that still match the current notebook and its interrupted request.</summary>
    public static IReadOnlyList<NotebookAnalysisBatchProgress> RestoreAnalysis(Notebook notebook, WorkState state)
    {
        if (state.Request is not { } request || state.Status is WorkStatus.Succeeded or WorkStatus.Pending ||
            request.BatchSize is < 1 or > BuildNotebookRequest.MaxBatchSize || request.MaxPromptTokens is < 1 ||
            request.Source.Language != notebook.SourceLanguage || request.ExplanationLanguage != notebook.TargetLanguage)
        {
            return [];
        }

        var provider = state.AnalysisProvider ?? state.AnalysisBatches.Values.LastOrDefault(b => b.Provider.StartsWith("gemini:", StringComparison.Ordinal))?.Provider;
        if (provider is null || provider.StartsWith("mock", StringComparison.Ordinal))
        {
            return [];
        }

        var all = notebook.Dialogues.ToArray();
        var first = (request.From ?? 1) - 1;
        var end = request.To ?? all.Length;
        if (first < 0 || first >= end || end > all.Length)
        {
            return [];
        }

        IReadOnlyList<PlannedBatch> batches;
        try
        {
            batches = PlanBatches(request, all, first, end - first);
        }
        catch (InvalidDataException)
        {
            return [];
        }

        var restored = new List<NotebookAnalysisBatchProgress>();
        for (var index = 0; index < batches.Count; index++)
        {
            var (absolute, core, batch) = batches[index];
            var key = BatchKey(provider, batch);
            if (state.Analyses.TryGetValue(key, out var results))
            {
                AnalysisResultValidator.Validate(core.Select(d => d.Id).ToArray(), results);
                restored.Add(new(index + 1, batches.Count, absolute, batch, true, all,
                    BindBatch(results, all, absolute, core), results.Sum(r => r.SkippedSentenceCards)));
            }
        }

        return restored;
    }

    private static List<PlannedBatch> PlanBatches(BuildNotebookRequest request, Dialogue[] all, int first, int count,
        CancellationToken cancellationToken = default)
    {
        var batches = new List<PlannedBatch>();
        var end = first + count;
        for (var start = first; start < end;)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var size = Math.Min(request.BatchSize, end - start);
            while (true)
            {
                var core = all[start..(start + size)];
                var input = CreateBatch(request, all, start, core);
                if (request.MaxPromptTokens is not { } limit || SubtitlePromptBudget.Estimate(input) <= limit)
                {
                    batches.Add(new(start, core, input));
                    start += size;
                    break;
                }

                if (size == 1)
                    throw new InvalidDataException($"Dialogue line {start + 1}, including the prompt and context, exceeds the estimated input token limit. Raise the limit or shorten the subtitle.");
                size = (size + 1) / 2;
            }
        }

        return batches;
    }

    private sealed record PlannedBatch(int First, Dialogue[] Core, SubtitleAnalysisBatch Input);

    private static SubtitleAnalysisBatch CreateBatch(BuildNotebookRequest request, Dialogue[] all, int first, Dialogue[] core) =>
        new(request.Source.Language, request.ExplanationLanguage,
            core.Select(d => new SubtitleAnalysisItem(d.Id, d.OriginalText, d.Translation)).ToArray(),
            all.Skip(Math.Max(0, first - ContextSize)).Take(Math.Min(ContextSize, first)).Select(ToContext).ToArray(),
            all.Skip(first + core.Length).Take(ContextSize).Select(ToContext).ToArray()) { CardKinds = request.CardKinds };

    /// <summary>Plans the same batches as a build, without writing files or invoking the analyzer.</summary>
    public async Task<AnalysisEstimate> EstimateAnalysisAsync(BuildNotebookRequest request, CancellationToken cancellationToken = default)
    {
        request = request.Normalize();
        var notebook = await notebooks.LoadAsync(request.WorkDirectory, cancellationToken);
        var all = await LoadDialoguesAsync(request, notebook, cancellationToken, persist: false);
        var (first, selected) = SelectRange(request, all);
        var batches = PlanBatches(request, all, first, selected.Length, cancellationToken);
        var state = await store.LoadAsync(request.WorkDirectory, cancellationToken);
        var cached = 0;
        long inputTokens = 0;
        foreach (var batch in batches)
        {
            var reusable = false;
            if (analyzer is not null && state?.Analyses.TryGetValue(BatchKey(analyzer.CacheKey, batch.Input), out var results) == true)
            {
                try
                {
                    AnalysisResultValidator.Validate(batch.Core.Select(d => d.Id).ToArray(), results);
                    _ = BindBatch(results, all, batch.First, batch.Core);
                    reusable = true;
                }
                catch (InvalidDataException) { }
            }
            if (reusable) cached++;
            else inputTokens += SubtitlePromptBudget.Estimate(batch.Input);
        }
        return new(selected.Length, batches.Count, cached, inputTokens);
    }

    private static string BatchKey(string provider, SubtitleAnalysisBatch batch) =>
        Sha256.OfText(JsonSerializer.Serialize(new { Version = 2, Provider = provider, Batch = batch }));

    private static Dialogue[] BindBatch(IReadOnlyList<DialogueAnalysisResult> results, Dialogue[] all, int index, Dialogue[] core)
    {
        var byId = results.ToDictionary(r => r.DialogueId, r => r.Analysis);
        return core.Select((dialogue, i) => dialogue.WithAnalysis(BindLearningCards(byId[dialogue.Id], all, index + i))).ToArray();
    }

    private static AnalysisDraft BindLearningCards(AnalysisDraft analysis, Dialogue[] dialogues, int index)
    {
        if (analysis.Cards is not { } cards)
        {
            return analysis;
        }

        var bound = new List<LearningCard>(cards.Count);
        foreach (var card in cards)
        {
            if (card.FollowingCues >= dialogues.Length - index)
            {
                throw new InvalidDataException("The study card references dialogue outside the subtitle range.");
            }

            var sources = LearningCardSources.GetCues(dialogues, index, card.FollowingCues);
            if (!LearningCardSources.MatchesQuote(card.Quote, sources.Select(d => d.OriginalText).ToArray()))
            {
                throw new InvalidDataException("The study card quote does not match the source subtitles.");
            }

            bound.Add(card with { SourceFingerprint = LearningCardSources.Fingerprint(sources), Audio = null });
        }

        return analysis with { Cards = bound };
    }

    private async Task<int> ExtractAudioAsync(
        BuildNotebookRequest request,
        WorkState state,
        PreparedMedia media,
        Dialogue[] all,
        int first,
        Dialogue[] selected,
        Action<string>? progress,
        CancellationToken cancellationToken,
        bool persistCheckpoint = true)
    {
        var cachedCount = 0;
        for (var i = 0; i < selected.Length; i++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var dialogue = selected[i];
            var (audio, cached) = await ExtractClipAsync(request, state, media, dialogue.Id, dialogue.Range, cancellationToken, persistCheckpoint);
            cachedCount += cached ? 1 : 0;
            dialogue = dialogue.WithAudio(audio);

            if (dialogue.Analysis is { Cards: { } cards } analysis && cards.Any(card => card.FollowingCues > 0))
            {
                var spanAudio = new Dictionary<int, AudioClip>();
                foreach (var card in cards.Where(card => card.FollowingCues > 0))
                {
                    var count = card.FollowingCues;
                    if (spanAudio.ContainsKey(count) || LearningCardSources.Resolve(all, first + i, card) is not { } sources)
                    {
                        continue;
                    }

                    var range = new TimeRange(sources[0].Start, sources.Max(d => d.End));
                    var id = StableId($"card-audio:{dialogue.Id}:{count}");
                    var (clip, reused) = await ExtractClipAsync(request, state, media, id, range, cancellationToken, persistCheckpoint);
                    cachedCount += reused ? 1 : 0;
                    spanAudio.Add(count, clip);
                }

                dialogue = dialogue.WithAnalysis(analysis with
                {
                    Cards = cards.Select(card => card with
                    {
                        Audio = spanAudio.TryGetValue(card.FollowingCues, out var clip) &&
                            LearningCardSources.Resolve(all, first + i, card) is not null ? clip : null,
                    }).ToArray(),
                });
            }

            selected[i] = dialogue;
            progress?.Invoke($"Audio {i + 1}/{selected.Length}{(cached ? " (cached)" : "")}");
        }

        return cachedCount;
    }

    private async Task<(AudioClip Clip, bool Cached)> ExtractClipAsync(
        BuildNotebookRequest request, WorkState state, PreparedMedia media, Guid id, TimeRange sourceRange,
        CancellationToken cancellationToken, bool persistCheckpoint)
    {
        var extension = request.AudioFormat.ToString().ToLowerInvariant();
        var range = sourceRange.Pad(request.PaddingMs, media.Info.DurationMs);
        if (state.AudioRanges.TryGetValue(id, out var adjusted) &&
            adjusted.Fingerprint == AudioRangeFingerprint(media, sourceRange))
            range = TimeRange.FromMilliseconds(adjusted.StartMs, adjusted.EndMs);
        var clipKey = Sha256.OfText($"{media.Sha256}|{range.StartMs}|{range.EndMs}|{request.AudioTrack}|{extension}|encoder-v1");
        var cached = state.Clips.TryGetValue(id, out var clip) && clip.InputHash == clipKey &&
            await IsIntactAsync(request.WorkDirectory, clip, cancellationToken);
        if (!cached)
        {
            var relative = $"{WorkDirectoryLayout.AudioFolder}/{id:N}-{clipKey[..16]}.{extension}";
            var output = ResolveAssetPath(request.WorkDirectory, relative);
            var extracted = await extractor.ExtractAsync(
                new AudioClipRequest(request.MediaPath!, range, request.AudioTrack, request.AudioFormat, output), cancellationToken);
            if (Math.Abs(extracted.DurationMs - range.Duration.TotalMilliseconds) > ClipDurationToleranceMs)
            {
                throw new InvalidDataException($"Audio clip for {id} failed duration validation.");
            }

            clip = new ClipCheckpoint(
                clipKey, relative, await Sha256.OfFileAsync(output, cancellationToken), extracted.DurationMs, range.StartMs, range.EndMs);
            state.Clips[id] = clip;
            if (persistCheckpoint)
                await store.SaveAsync(request.WorkDirectory, state, cancellationToken);
        }

        return (new AudioClip(clip!.RelativePath, clip.Sha256, clip.StartMs, clip.EndMs, clip.DurationMs), cached);
    }

    private static async Task<bool> IsIntactAsync(string workDirectory, ClipCheckpoint clip, CancellationToken cancellationToken)
    {
        var path = ResolveAssetPath(workDirectory, clip.RelativePath);
        return File.Exists(path) && await Sha256.OfFileAsync(path, cancellationToken) == clip.Sha256;
    }

    private static BuildSummary Summarize(
        Dialogue[] dialogues, string analysisProvider, int batchCount, int cachedBatches, int cachedClips)
    {
        int Count(AlignmentStatus status) => dialogues.Count(d => d.AlignmentStatus == status);
        return new BuildSummary(
            dialogues.Length,
            Count(AlignmentStatus.Matched),
            Count(AlignmentStatus.NeedsReview),
            Count(AlignmentStatus.Unmatched),
            Count(AlignmentStatus.Reviewed),
            batchCount,
            cachedBatches,
            dialogues.Count(d => d.Audio is not null) + dialogues.SelectMany(d => d.Analysis?.Cards ?? [])
                .Select(card => card.Audio?.Path).OfType<string>().Distinct().Count(),
            cachedClips,
            analysisProvider);
    }

    private static SubtitleContext ToContext(Dialogue dialogue) => new(dialogue.OriginalText, dialogue.Translation);

    private static Guid MediaId(Guid notebookId) => StableId($"{notebookId}:media");

    private static Guid StableId(string value) => new(SHA256.HashData(Encoding.UTF8.GetBytes(value)).AsSpan(0, 16));

    private static string ResolveAssetPath(string workDirectory, string relative)
    {
        var root = Path.GetFullPath(Path.Combine(workDirectory, WorkDirectoryLayout.AudioFolder)) + Path.DirectorySeparatorChar;
        var full = Path.GetFullPath(Path.Combine(workDirectory, relative));
        if (Path.IsPathRooted(relative) || !full.StartsWith(root, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidDataException("Audio asset must be inside the work audio directory.");
        }

        return full;
    }

    private sealed record PreparedMedia(MediaInfo Info, string Sha256);
}
