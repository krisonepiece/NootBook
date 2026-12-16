using System.Text.Json;
using NootBook.Application.Analysis;
using NootBook.Application.Notebooks.BuildNotebook;
using NootBook.Infrastructure.Analysis;
using NootBook.Infrastructure.Persistence;
using NootBook.Infrastructure.Subtitles;
using NootBook.Package.Sqlite;
using NootBook.Tests.Fakes;

namespace NootBook.Tests.Infrastructure;

public sealed class GeminiAiSubtitleAnalyzerTests : IDisposable
{
    private const string SyntheticKey = "synthetic-not-a-real-api-key";
    private readonly string root = Path.Combine(Path.GetTempPath(), "nootbook-gemini-" + Guid.NewGuid().ToString("N"));
    private readonly HttpClient client = new(new HttpClientHandler { AllowAutoRedirect = false }) { Timeout = Timeout.InfiniteTimeSpan };

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(20)]
    public async Task AnalyzeAsync_ValidStructuredResponse_SendsOnlyAllowedDtoAndHeaderKey(int count)
    {
        await using var server = new LoopbackGeminiServer((request, _) => LoopbackGeminiServer.Success(request));
        var batch = Batch(count);

        var results = await Analyzer(server).AnalyzeAsync(batch);

        Assert.Equal(batch.Items.Select(i => i.DialogueId), results.Select(r => r.DialogueId));
        Assert.All(results, r => Assert.Equal("合成解說", r.Analysis.Explanation));
        var request = Assert.Single(server.Requests);
        Assert.Equal($"POST /v1beta/models/{AiConfiguration.DefaultModel}:generateContent HTTP/1.1", request.RequestLine);
        Assert.Equal(SyntheticKey, request.Headers["x-goog-api-key"]);
        Assert.StartsWith("application/json", request.Headers["Content-Type"]);
        Assert.DoesNotContain(SyntheticKey, request.RequestLine);
        Assert.DoesNotContain(SyntheticKey, request.Body);
        using var body = JsonDocument.Parse(request.Body);
        Assert.Equal("application/json", body.RootElement.GetProperty("generationConfig").GetProperty("responseMimeType").GetString());
        var cardSchema = body.RootElement.GetProperty("generationConfig").GetProperty("responseJsonSchema")
            .GetProperty("properties").GetProperty("cards");
        Assert.False(cardSchema.TryGetProperty("maxItems", out _));
        Assert.False(cardSchema.TryGetProperty("minItems", out _));
        var card = cardSchema.GetProperty("items");
        Assert.Contains("example", card.GetProperty("required").EnumerateArray().Select(p => p.GetString()));
        var followingCues = card.GetProperty("properties").GetProperty("followingCues");
        Assert.Equal("integer", followingCues.GetProperty("type").GetString());
        Assert.False(followingCues.TryGetProperty("minimum", out _));
        Assert.False(followingCues.TryGetProperty("maximum", out _));
        Assert.All(results, r => Assert.Equal("Synthetic example.", Assert.Single(r.Analysis.Cards!).Example));
        Assert.All(results, r => Assert.Equal("B1", Assert.Single(r.Analysis.Cards!).CefrLevel));
        var sent = request.ReadBatch();
        Assert.Equal("ja", sent.SourceLanguage);
        Assert.Equal("fr", sent.TargetLanguage);
        Assert.Equal(batch.Before, sent.Before);
        Assert.Equal(batch.After, sent.After);
        var text = body.RootElement.GetProperty("contents")[0].GetProperty("parts")[0].GetProperty("text").GetString()!;
        using var dto = JsonDocument.Parse(text);
        Assert.Equal(new[] { "sourceLanguage", "targetLanguage", "items", "before", "after" }, dto.RootElement.EnumerateObject().Select(p => p.Name));
    }

    [Theory]
    [InlineData("take a break", "verb", true)]
    [InlineData("take a break", null, true)]
    [InlineData("take a break", "phrasal verb", true)]
    [InlineData("take", "verb", false)]
    public async Task DraftStudyCardAsync_RequiresWholeTextAndKnownPartOfSpeech(string quote, string? partOfSpeech, bool valid)
    {
        await using var server = new LoopbackGeminiServer((request, _) =>
        {
            var item = Assert.Single(request.ReadBatch().Items);
            return LoopbackGeminiServer.CardResponse(new
            {
                dialogueId = item.DialogueId, kind = "phrase", quote, meaning = "休息一下",
                usage = "提議休息", example = "Let's take a break.", followingCues = 0, cefrLevel = "B1",
                vocabulary = partOfSpeech is null ? null : new { partOfSpeech },
            });
        });

        var generate = () => StudyCardDraftGenerator.GenerateAsync(Analyzer(server), "take a break", "en", "zh-Hant",
            maxPromptTokens: null, CancellationToken.None);
        if (valid)
        {
            var card = Assert.IsType<NootBook.Domain.Dialogues.LearningCard>(await generate());
            Assert.Equal("take a break", card.Quote);
            Assert.Equal("B1", card.CefrLevel);
            // An unknown part of speech is dropped rather than failing the draft.
            Assert.Equal(partOfSpeech == "phrasal verb" ? null : partOfSpeech, card.Vocabulary?.PartOfSpeech);
        }
        else
        {
            await Assert.ThrowsAsync<InvalidDataException>(generate);
        }

        var request = Assert.Single(server.Requests);
        var sent = request.ReadBatch();
        Assert.Equal("en", sent.SourceLanguage);
        Assert.Equal("zh-Hant", sent.TargetLanguage);
        Assert.Equal("take a break", Assert.Single(sent.Items).OriginalText);
        Assert.Null(sent.Items[0].Translation);
        Assert.Empty(sent.Before);
        Assert.Empty(sent.After);
        using var body = JsonDocument.Parse(request.Body);
        Assert.Equal(LearningCardResponse.InstructionFor(sent with { IsStudyCardDraft = true }),
            body.RootElement.GetProperty("systemInstruction").GetProperty("parts")[0].GetProperty("text").GetString());
        var partOfSpeechSchema = body.RootElement.GetProperty("generationConfig").GetProperty("responseJsonSchema")
            .GetProperty("properties").GetProperty("cards").GetProperty("items").GetProperty("properties")
            .GetProperty("vocabulary").GetProperty("properties").GetProperty("partOfSpeech");
        Assert.Equal(new[] { "noun", "verb", "adjective", "adverb", "pronoun", "preposition", "conjunction",
                "interjection", "determiner", "numeral", "particle", "auxiliary" },
            partOfSpeechSchema.GetProperty("enum").EnumerateArray().Select(value => value.GetString()));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AnalyzeAsync_GenerationOverrides_AreOptionalAndIsolateCache(bool overridden)
    {
        await using var server = new LoopbackGeminiServer((request, _) => LoopbackGeminiServer.Success(request));
        var configuration = new AiConfiguration(AiConfiguration.DefaultModel, SyntheticKey,
            options: overridden ? new(MaxOutputTokens: 3072, Temperature: 0.3m) : null);
        var analyzer = new GeminiAiSubtitleAnalyzer(client, configuration, server.BaseUri, TimeSpan.FromSeconds(5));

        await analyzer.AnalyzeAsync(Batch(1));

        using var json = JsonDocument.Parse(Assert.Single(server.Requests).Body);
        var generation = json.RootElement.GetProperty("generationConfig");
        Assert.Equal(overridden ? 3072 : 16_384, generation.GetProperty("maxOutputTokens").GetInt32());
        Assert.Equal(overridden, generation.TryGetProperty("temperature", out var temperature));
        if (overridden)
            Assert.Equal(0.3m, temperature.GetDecimal());
        Assert.Equal(overridden, analyzer.CacheKey.Contains(":options:", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData(429)]
    [InlineData(503)]
    public async Task AnalyzeAsync_TransientStatus_RetriesSamePayloadThenSucceeds(int status)
    {
        await using var server = new LoopbackGeminiServer((request, call) => call == 1
            ? new GeminiStubResponse(status, "{}", "Retry-After: 0\r\n")
            : LoopbackGeminiServer.Success(request));

        var results = await Analyzer(server).AnalyzeAsync(Batch());

        Assert.Equal(2, results.Count);
        Assert.Equal(2, server.Requests.Count);
        Assert.Single(server.Requests.Select(r => r.Body).Distinct());
    }

    [Theory]
    [InlineData(400)]
    [InlineData(401)]
    [InlineData(403)]
    [InlineData(402)]
    public async Task AnalyzeAsync_PermanentStatus_DoesNotRetryOrEchoProviderBody(int status)
    {
        await using var server = new LoopbackGeminiServer((_, _) => new GeminiStubResponse(status, SyntheticKey + " private-subtitle"));

        var error = await Assert.ThrowsAsync<IOException>(() => Analyzer(server).AnalyzeAsync(Batch()));

        Assert.Contains(status.ToString(), error.Message);
        if (status == 400)
        {
            Assert.Contains("schema", error.Message);
            Assert.DoesNotContain("account quota", error.Message);
        }

        Assert.DoesNotContain(SyntheticKey, error.ToString());
        Assert.DoesNotContain("private-subtitle", error.ToString());
        Assert.Single(server.Requests);
    }

    [Fact]
    public async Task AnalyzeAsync_RateLimitExhausted_StopsAfterMaxAttempts()
    {
        await using var server = new LoopbackGeminiServer((_, _) => new GeminiStubResponse(429, "{}", "Retry-After: 0\r\n"));

        await Assert.ThrowsAsync<IOException>(() => Analyzer(server).AnalyzeAsync(Batch()));

        Assert.Equal(AiAnalysisHttp.MaxAttempts, server.Requests.Count);
    }

    [Fact]
    public async Task AnalyzeAsync_ModelOverloaded_RetriesThenExplainsWithoutEchoingBody()
    {
        const string body = """{"error":{"code":503,"message":"This model is currently experiencing high demand. private-subtitle","status":"UNAVAILABLE"}}""";
        await using var server = new LoopbackGeminiServer((_, _) => new GeminiStubResponse(503, body, "Retry-After: 0\r\n"));

        var error = await Assert.ThrowsAsync<IOException>(() => Analyzer(server).AnalyzeAsync(Batch()));

        Assert.Equal(AiAnalysisHttp.MaxAttempts, server.Requests.Count);
        Assert.Contains("HTTP 503", error.Message);
        Assert.Contains("overloaded", error.Message);
        Assert.Contains("Completed batches were saved", error.Message);
        Assert.DoesNotContain("private-subtitle", error.ToString());
    }

    [Fact]
    public void Backoff_ServerErrors_SpanSeveralMinutesBeforeGivingUp()
    {
        var total = Enumerable.Range(0, AiAnalysisHttp.MaxAttempts - 1)
            .Aggregate(TimeSpan.Zero, (sum, attempt) => sum + AiAnalysisHttp.Backoff(attempt, rateLimited: false));

        Assert.InRange(total, TimeSpan.FromMinutes(3), TimeSpan.FromMinutes(5));
    }

    [Theory]
    [InlineData(503, "", true)]
    [InlineData(500, "The model is overloaded.", true)]
    [InlineData(502, "Bad gateway", false)]
    [InlineData(429, "overloaded", false)]
    public void IsOverloaded_RecognisesHighDemand(int status, string body, bool expected) =>
        Assert.Equal(expected, AiAnalysisHttp.IsOverloaded((System.Net.HttpStatusCode)status, body));

    [Fact]
    public async Task AnalyzeAsync_LongRetryAfter_StopsInsteadOfRetryingEarly()
    {
        await using var server = new LoopbackGeminiServer((_, _) => new GeminiStubResponse(429, "{}", "Retry-After: 900\r\n"));

        var error = await Assert.ThrowsAsync<IOException>(() => Analyzer(server).AnalyzeAsync(Batch()));

        Assert.Contains("15 minutes", error.Message);
        Assert.Single(server.Requests);
    }

    [Fact]
    public async Task AnalyzeAsync_GeminiRetryDelayInBody_IsHonoured()
    {
        const string body = """{"error":{"code":429,"status":"RESOURCE_EXHAUSTED","details":[{"@type":"type.googleapis.com/google.rpc.QuotaFailure","violations":[{"quotaId":"GenerateRequestsPerMinutePerProjectPerModel-FreeTier"}]},{"@type":"type.googleapis.com/google.rpc.RetryInfo","retryDelay":"1s"}]}}""";
        await using var server = new LoopbackGeminiServer((request, call) => call == 1
            ? new GeminiStubResponse(429, body)
            : LoopbackGeminiServer.Success(request));
        var watch = System.Diagnostics.Stopwatch.StartNew();

        var results = await Analyzer(server).AnalyzeAsync(Batch());

        Assert.Equal(2, results.Count);
        Assert.Equal(2, server.Requests.Count);
        Assert.InRange(watch.Elapsed, TimeSpan.FromMilliseconds(900), TimeSpan.FromSeconds(10));
    }

    [Fact]
    public async Task AnalyzeAsync_DailyQuotaExhausted_StopsWithoutRetry()
    {
        const string body = """{"error":{"code":429,"status":"RESOURCE_EXHAUSTED","details":[{"@type":"type.googleapis.com/google.rpc.QuotaFailure","violations":[{"quotaId":"GenerateRequestsPerDayPerProjectPerModel-FreeTier"}]},{"@type":"type.googleapis.com/google.rpc.RetryInfo","retryDelay":"20s"}]}}""";
        await using var server = new LoopbackGeminiServer((_, _) => new GeminiStubResponse(429, body));

        var error = await Assert.ThrowsAsync<IOException>(() => Analyzer(server).AnalyzeAsync(Batch()));

        Assert.Contains("daily quota", error.Message);
        Assert.Single(server.Requests);
    }

    [Theory]
    [InlineData("1s", 1000)]
    [InlineData("6m0s", 360_000)]
    [InlineData("250ms", 250)]
    [InlineData("1h2m3.5s", 3_723_500)]
    public void ParseDuration_OpenAiResetFormats(string value, int expectedMs) =>
        Assert.Equal(TimeSpan.FromMilliseconds(expectedMs), AiAnalysisHttp.ParseDuration(value));

    [Theory]
    [InlineData("unknown-id")]
    [InlineData("missing-fields")]
    [InlineData("null-items")]
    [InlineData("too-many-cards")]
    [InlineData("too-many-cues")]
    public async Task AnalyzeAsync_PartlyInvalidCards_DropsOnlyThoseCards(string scenario)
    {
        await using var server = new LoopbackGeminiServer((request, _) =>
        {
            var item = request.ReadBatch().Items[0];
            var invalid = scenario switch
            {
                "unknown-id" => LoopbackGeminiServer.Card(Guid.NewGuid(), item.OriginalText),
                "missing-fields" => new { dialogueId = item.DialogueId },
                "null-items" => null,
                "too-many-cards" => LoopbackGeminiServer.Card(item.DialogueId, "distinct quote 4"),
                "too-many-cues" => LoopbackGeminiServer.Card(item.DialogueId, item.OriginalText, "sentence", 3),
                _ => throw new ArgumentOutOfRangeException(nameof(scenario)),
            };
            var valid = Enumerable.Range(1, 3).Select(index => LoopbackGeminiServer.Card(item.DialogueId, item.OriginalText, index switch
            {
                1 => "phrase",
                2 => "word",
                _ => "sentence",
            }));
            return LoopbackGeminiServer.CardResponse(valid.Append(invalid).ToArray()!);
        });

        var results = await Analyzer(server).AnalyzeAsync(Batch());

        Assert.Equal(3, results[0].Analysis.Cards!.Count);
        Assert.Single(server.Requests);
    }

    [Theory]
    [InlineData("invalid-json")]
    [InlineData("blocked")]
    [InlineData("truncated")]
    [InlineData("missing-list")]
    public async Task AnalyzeAsync_InvalidOutput_RejectsWithoutRetry(string scenario)
    {
        await using var server = new LoopbackGeminiServer((request, _) =>
        {
            var item = request.ReadBatch().Items[0];
            var output = scenario switch
            {
                "invalid-json" => "{",
                "blocked" => """{"promptFeedback":{"blockReason":"SAFETY"}}""",
                "truncated" => LoopbackGeminiServer.Envelope("{}", "MAX_TOKENS"),
                "missing-fields" => LoopbackGeminiServer.CardResponse(new { dialogueId = item.DialogueId }).Body,
                "missing-list" => LoopbackGeminiServer.Envelope("{}"),
                "null-items" => LoopbackGeminiServer.Envelope("""{"cards":[null]}"""),
                "unknown-id" => LoopbackGeminiServer.CardResponse(LoopbackGeminiServer.Card(Guid.NewGuid(), item.OriginalText)).Body,
                "too-many-cards" => LoopbackGeminiServer.CardResponse(Enumerable.Range(1, 4)
                    .Select(index => LoopbackGeminiServer.Card(item.DialogueId, $"distinct quote {index}")).ToArray()).Body,
                "too-many-cues" => LoopbackGeminiServer.CardResponse(
                    LoopbackGeminiServer.Card(item.DialogueId, item.OriginalText, "sentence", 3)).Body,
                _ => throw new ArgumentOutOfRangeException(nameof(scenario)),
            };
            return new GeminiStubResponse(200, output);
        });

        await Assert.ThrowsAsync<InvalidDataException>(() => Analyzer(server).AnalyzeAsync(Batch()));
        Assert.Single(server.Requests);
    }

    [Fact]
    public async Task AnalyzeAsync_InventedSentence_SkipsOnlyThatCard()
    {
        await using var server = new LoopbackGeminiServer((request, _) =>
        {
            var item = request.ReadBatch().Items[0];
            return LoopbackGeminiServer.CardResponse(
                LoopbackGeminiServer.Card(item.DialogueId, item.OriginalText),
                LoopbackGeminiServer.Card(item.DialogueId, "invented sentence", "sentence", 1));
        });

        var results = await Analyzer(server).AnalyzeAsync(Batch());

        Assert.Equal(1, results[0].SkippedSentenceCards);
        Assert.Equal("phrase", Assert.Single(results[0].Analysis.Cards!).Kind);
        Assert.Empty(results[1].Analysis.Cards!);
        Assert.Single(server.Requests);
    }

    [Fact]
    public async Task AnalyzeAsync_InventedExpression_DiscardsWithoutRetry()
    {
        await using var server = new LoopbackGeminiServer((request, _) =>
        {
            var cards = request.ReadBatch().Items.Select(i => LoopbackGeminiServer.Card(i.DialogueId, "invented phrase"));
            return LoopbackGeminiServer.CardResponse(cards.ToArray());
        });

        var results = await Analyzer(server).AnalyzeAsync(Batch());

        Assert.All(results, result => { Assert.Empty(result.Analysis.Expressions); Assert.Empty(result.Analysis.Cards!); });
        Assert.Single(server.Requests);
    }

    [Fact]
    public async Task AnalyzeAsync_CancelledInFlight_StopsWithoutRetry()
    {
        await using var server = new LoopbackGeminiServer((request, _) => LoopbackGeminiServer.Success(request) with { Delay = TimeSpan.FromSeconds(10) });
        using var cancellation = new CancellationTokenSource();
        var task = Analyzer(server).AnalyzeAsync(Batch(), cancellation.Token);
        await server.FirstRequest.WaitAsync(TimeSpan.FromSeconds(5));

        await cancellation.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => task);
        Assert.Single(server.Requests);
    }

    [Fact]
    public async Task AnalyzeAsync_RequestTimeout_ReportsUncertainCompletionWithoutRetry()
    {
        await using var server = new LoopbackGeminiServer((request, _) => LoopbackGeminiServer.Success(request) with { Delay = TimeSpan.FromSeconds(10) });

        var error = await Assert.ThrowsAsync<TimeoutException>(() => Analyzer(server, TimeSpan.FromSeconds(1)).AnalyzeAsync(Batch()));

        Assert.Contains("billed", error.Message);
        Assert.Single(server.Requests);
    }

    [Fact]
    public async Task AnalyzeAsync_Redirected_DoesNotSendCredentialsToRedirectTarget()
    {
        await using var target = new LoopbackGeminiServer((request, _) => LoopbackGeminiServer.Success(request));
        await using var server = new LoopbackGeminiServer((_, _) => new GeminiStubResponse(302, "", $"Location: {target.BaseUri}\r\n"));

        await Assert.ThrowsAsync<IOException>(() => Analyzer(server).AnalyzeAsync(Batch()));

        Assert.Single(server.Requests);
        Assert.Empty(target.Requests);
    }

    [Theory]
    [InlineData(401)]
    [InlineData(400)]
    [InlineData(200)]
    public async Task HandleAsync_FailedRemoteBatch_PreservesCommittedEditsAndResumesOnlyMissingBatches(int failureStatus)
    {
        Directory.CreateDirectory(root);
        var source = Path.Combine(root, "source.srt");
        var target = Path.Combine(root, "target.srt");
        var text = string.Join("\n", Enumerable.Range(0, 3).Select(i => $"{i + 1}\n00:00:{i * 2:00},000 --> 00:00:{i * 2 + 1:00},000\nSynthetic {i}\n"));
        await File.WriteAllTextAsync(source, text);
        await File.WriteAllTextAsync(target, text.Replace("Synthetic", "合成"));
        var request = new BuildNotebookRequest(new(source, "en"), new(target, "zh-Hant"), "Synthetic", Path.Combine(root, "work")) { BatchSize = 1 };
        var repository = new SqliteNotebookRepository();
        var store = new JsonWorkStore();
        BuildNotebookHandler Handler(IAiSubtitleAnalyzer? analyzer) =>
            new(new SrtSubtitleParser(), analyzer, store, repository, new NeverProbe(), new NeverExtractor());
        var initial = await Handler(null).HandleAsync(request);
        var edited = await repository.EditAsync(request.WorkDirectory, initial.Notebook.Revision,
            n => n.UpdateDialogue(n.Dialogues[0].Edit(n.Dialogues[0].Start, n.Dialogues[0].End, n.Dialogues[0].OriginalText, "人工修訂")));
        var fail = true;
        await using var server = new LoopbackGeminiServer((item, call) => fail && (call == 2 || (failureStatus == 200 && call == 3))
            ? new GeminiStubResponse(failureStatus, failureStatus == 200 ? LoopbackGeminiServer.Envelope("""{"cards":null}""") : SyntheticKey)
            : LoopbackGeminiServer.Success(item));

        if (failureStatus == 200)
        {
            var error = await Assert.ThrowsAsync<InvalidDataException>(() => Handler(Analyzer(server)).HandleAsync(request));
            Assert.Contains("AI batch 2/3", error.Message);
            Assert.Contains("new response", error.Message);
            Assert.Contains("cards array", error.Message);
            Assert.Equal(error.Message, (await store.LoadAsync(request.WorkDirectory))!.Error);
        }
        else
        {
            await Assert.ThrowsAsync<IOException>(() => Handler(Analyzer(server)).HandleAsync(request));
        }

        var retained = (await repository.LoadAsync(request.WorkDirectory))!;
        Assert.Equal(edited.Revision, retained.Revision);
        Assert.Equal("人工修訂", retained.Dialogues[0].Translation);
        fail = false;
        var result = await Handler(Analyzer(server)).HandleAsync(request);
        var expectedRequests = failureStatus == 200 ? 5 : 4;
        Assert.Equal(expectedRequests, server.Requests.Count);
        Assert.Equal(1, result.Summary.CachedAnalysisBatches);
        Assert.Equal("人工修訂", result.Notebook.Dialogues[0].Translation);
        Assert.StartsWith("gemini:", result.Notebook.AnalysisProvider);
        Assert.All(result.Notebook.Dialogues, d => Assert.NotNull(d.Analysis));
        await Handler(Analyzer(server)).HandleAsync(request);
        Assert.Equal(expectedRequests, server.Requests.Count);
        var changedModel = new GeminiAiSubtitleAnalyzer(client, new("gemini-another", SyntheticKey), server.BaseUri, TimeSpan.FromSeconds(5));
        var changed = await Handler(changedModel).HandleAsync(request);
        Assert.Equal(expectedRequests + 3, server.Requests.Count);
        Assert.Equal(0, changed.Summary.CachedAnalysisBatches);

        foreach (var file in Directory.EnumerateFiles(request.WorkDirectory, "*.json"))
        {
            Assert.DoesNotContain(SyntheticKey, await File.ReadAllTextAsync(file));
        }

        Assert.All(server.Requests, r => Assert.DoesNotContain(root, r.Body));
    }

    [Fact]
    public async Task AnalyzeAsync_DuplicateCards_KeepsOneVerifiedCard()
    {
        var batch = Batch(1);
        var item = Assert.Single(batch.Items);
        var card = LoopbackGeminiServer.Card(item.DialogueId, item.OriginalText);
        await using var server = new LoopbackGeminiServer((_, _) => LoopbackGeminiServer.CardResponse(card, card, card, card));

        var result = Assert.Single(await Analyzer(server).AnalyzeAsync(batch));

        Assert.Equal(item.OriginalText, Assert.Single(result.Analysis.Cards!).Quote);
        Assert.Single(server.Requests);
    }

    private GeminiAiSubtitleAnalyzer Analyzer(LoopbackGeminiServer server, TimeSpan? timeout = null) =>
        new(client, new AiConfiguration(AiConfiguration.DefaultModel, SyntheticKey), server.BaseUri, timeout ?? TimeSpan.FromSeconds(5));

    private static SubtitleAnalysisBatch Batch(int count = 2) => new("ja", "fr",
        Enumerable.Range(0, count).Select(i => new SubtitleAnalysisItem(
            Guid.NewGuid(), i % 2 == 0 ? "おはよう" : "ありがとう", i % 2 == 0 ? "Bonjour" : "Merci")).ToArray(),
        [new("前", "Avant")], [new("後", "Après")]);

    public void Dispose()
    {
        client.Dispose();
        if (Directory.Exists(root))
        {
            Directory.Delete(root, recursive: true);
        }
    }
}
