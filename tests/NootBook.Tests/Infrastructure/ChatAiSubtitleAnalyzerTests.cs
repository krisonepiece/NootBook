using System.Net;
using System.Text.Json;
using NootBook.Application.Analysis;
using NootBook.Desktop.ViewModels;
using NootBook.Infrastructure.Analysis;
using NootBook.Tests.Fakes;

namespace NootBook.Tests.Infrastructure;

public sealed class ChatAiSubtitleAnalyzerTests
{
    [Theory]
    [InlineData(AiProvider.Gemini)]
    [InlineData(AiProvider.OpenAI)]
    [InlineData(AiProvider.OpenAICompatible)]
    [InlineData(AiProvider.Claude)]
    [InlineData(AiProvider.Ollama)]
    public async Task ExplainAsync_SendsOnlyTheSelectedTextAndItsSentence(AiProvider provider)
    {
        var expectedExplanation = new SubtitleExplanation("稍後回電", "答應之後再打電話給對方時使用。", "I'll call you back tonight.", "我等一下再打給你。")
        {
            DictionaryForm = "call back", Pattern = "call + someone + back",
        };
        var model = provider == AiProvider.Gemini ? AiConfiguration.DefaultModel : "example-model";
        var settings = new MemoryAiConfigurationStore
        {
            Value = new AiConfiguration(model, "synthetic-key", provider: provider,
                endpoint: provider == AiProvider.OpenAICompatible ? "https://example.test/v1" : null),
        };
        using var client = new HttpClient(new TestHandler(async (request, token) =>
        {
            var body = await request.Content!.ReadAsStringAsync(token);
            Assert.DoesNotContain("synthetic-key", body);
            using var json = JsonDocument.Parse(body);
            string? submitted;
            if (provider == AiProvider.Gemini)
            {
                submitted = json.RootElement.GetProperty("contents")[0].GetProperty("parts")[0].GetProperty("text").GetString();
            }
            else
            {
                var messages = json.RootElement.GetProperty("messages");
                submitted = messages[messages.GetArrayLength() - 1].GetProperty("content").GetString();
            }
            using var dto = JsonDocument.Parse(submitted!);
            string[] allowed = ["sourceLanguage", "targetLanguage", "selection", "sentence", "previousLine", "nextLine", "isWholeSentence"];
            Assert.All(dto.RootElement.EnumerateObject(), property => Assert.Contains(property.Name, allowed));
            Assert.Equal("Bye.", dto.RootElement.GetProperty("nextLine").GetString());
            Assert.Equal("zh-Hant", dto.RootElement.GetProperty("targetLanguage").GetString());
            Assert.Equal("call back", dto.RootElement.GetProperty("selection").GetString());
            Assert.Equal("I'll call back.", dto.RootElement.GetProperty("sentence").GetString());

            var text = JsonSerializer.Serialize(new
            {
                meaning = expectedExplanation.Meaning, usage = expectedExplanation.Usage, example = expectedExplanation.Example,
                sentenceMeaning = expectedExplanation.SentenceMeaning, dictionaryForm = "call back", partOfSpeech = "", pattern = "call + someone + back",
            });
            object response = provider switch
            {
                AiProvider.Gemini => new { candidates = new[] { new { finishReason = "STOP", content = new { parts = new[] { new { text } } } } } },
                AiProvider.Claude => new { stop_reason = "end_turn", content = new[] { new { type = "text", text } } },
                AiProvider.Ollama => new { done = true, done_reason = "stop", message = new { content = text } },
                _ => new { choices = new[] { new { finish_reason = "stop", message = new { content = text } } } },
            };
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(JsonSerializer.Serialize(response)) };
        }));
        var analyzer = Assert.IsAssignableFrom<ISubtitleExplanationProvider>(await new AiAnalyzerFactory(settings, client).CreateAsync());

        Assert.Equal(expectedExplanation, await analyzer.ExplainAsync(new("en", "zh-Hant", "call back", "I'll call back.", null, "Bye.")));
    }

    [Theory]
    [InlineData(AiProvider.OpenAI, false)]
    [InlineData(AiProvider.Gemini, false)]
    [InlineData(AiProvider.OpenAI, true)]
    [InlineData(AiProvider.Gemini, true)]
    public async Task RepairAsync_SendsOnlySubtitleDataAndReadsTranslationProposals(AiProvider provider, bool directTranslation)
    {
        var text = directTranslation
            ? """{"fixes":[{"line":4,"translation":"明天見。"}]}"""
            : """{"fixes":[{"line":4,"kind":"supplemented","translation":"明天見。","cueSequences":[]}]}""";
        using var client = new HttpClient(new TestHandler(async (request, token) =>
        {
            using var body = JsonDocument.Parse(await request.Content!.ReadAsStringAsync(token));
            var root = body.RootElement;
            var content = provider == AiProvider.Gemini
                ? root.GetProperty("contents")[0].GetProperty("parts")[0].GetProperty("text").GetString()
                : root.GetProperty("messages")[1].GetProperty("content").GetString();
            using var data = JsonDocument.Parse(content!);
            string[] batchFields = directTranslation ? ["sourceLanguage", "targetLanguage", "lines"]
                : ["sourceLanguage", "targetLanguage", "allowSupplement", "lines"];
            Assert.Equal(batchFields,
                data.RootElement.EnumerateObject().Select(property => property.Name));
            var line = data.RootElement.GetProperty("lines")[0];
            string[] lineFields = directTranslation ? ["line", "original", "context"] : ["line", "original", "context", "candidates"];
            Assert.Equal(lineFields, line.EnumerateObject().Select(property => property.Name));
            Assert.Equal("See you tomorrow.", line.GetProperty("original").GetString());
            object response = provider == AiProvider.Gemini
                ? new { candidates = new[] { new { finishReason = "STOP", content = new { parts = new[] { new { text } } } } } }
                : new { choices = new[] { new { finish_reason = "stop", message = new { content = text } } } };
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(JsonSerializer.Serialize(response)) };
        }));
        var store = new MemoryAiConfigurationStore();
        var analyzer = new AiAnalyzerFactory(store, client).Create(new AiConfiguration("gemini-synthetic", "synthetic-key", provider: provider));
        var translator = Assert.IsAssignableFrom<ISubtitleTranslationProvider>(analyzer);

        var result = Assert.Single(await translator.RepairAsync(
            new("en", "zh-Hant", true, [new(4, "See you tomorrow.", ["Goodbye."], [new(3, "候選譯文")])])
            { DirectTranslation = directTranslation }, CancellationToken.None));

        Assert.Equal(4, result.Line);
        Assert.Equal("明天見。", result.Translation);
        Assert.Equal("supplemented", result.Kind);
        Assert.Empty(result.CueSequences);
    }

    [Fact]
    public void Parse_WordSelection_PreservesVocabularyAndExcludesOtherKinds()
    {
        var id = Guid.NewGuid();
        var batch = new SubtitleAnalysisBatch("en", "zh-Hant", [new(id, "She went home.", null)], [], []) { CardKinds = "word" };
        var json = $$$"""
            {"cards":[
              {"dialogueId":"{{{id}}}","kind":"word","quote":"went","meaning":"去","usage":"過去式","example":"I went home.",
               "dictionaryForm":"go","vocabulary":{"partOfSpeech":"verb","inflections":"go, went, gone"}},
              {"dialogueId":"{{{id}}}","kind":"phrase","quote":"went home","meaning":"回家","usage":"動詞片語","example":"She went home."}
            ]}
            """;

        var card = Assert.Single(Assert.Single(LearningCardResponse.Parse(json, batch, "Test")).Analysis.Cards!);

        Assert.Equal("went", card.Quote);
        Assert.Equal("go", card.DictionaryForm);
        Assert.Equal("verb", card.Vocabulary?.PartOfSpeech);
        Assert.Equal("go, went, gone", card.Vocabulary?.Inflections);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Parse_BothWorkflowsUseTheSameVocabularyFields(bool draft)
    {
        var id = Guid.NewGuid();
        var batch = new SubtitleAnalysisBatch("en", "zh-Hant", [new(id, "went", null)], [], []) { IsStudyCardDraft = draft };
        var json = $$$"""
            {"cards":[{"dialogueId":"{{{id}}}","kind":"word","quote":"went","meaning":"去","usage":"描述已發生的移動",
                "example":"They went home.","pattern":"go + to + place","cefrLevel":"A1","dictionaryForm":"go",
                "vocabulary":{"partOfSpeech":"verb","inflections":"go, went, gone","collocations":"go home, go abroad",
                    "synonyms":"travel, proceed","antonyms":"stay, remain","grammar":"went 是 go 的過去式"}}]}
            """;

        var card = Assert.Single(Assert.Single(LearningCardResponse.Parse(json, batch, "Test")).Analysis.Cards!);
        var vocabulary = Assert.IsType<NootBook.Domain.Dialogues.VocabularyDetails>(card.Vocabulary);
        Assert.Equal("go", card.DictionaryForm);
        Assert.Equal("描述已發生的移動", card.Usage);
        Assert.Equal("go + to + place", card.Pattern);
        Assert.Equal("go, went, gone", vocabulary.Inflections);
        Assert.Equal("go home, go abroad", vocabulary.Collocations);
        Assert.Equal("travel, proceed", vocabulary.Synonyms);
        Assert.Equal("stay, remain", vocabulary.Antonyms);
        Assert.Equal("went 是 go 的過去式", vocabulary.Grammar);
        // Fixable deviations are repaired instead of failing the whole batch.
        NootBook.Domain.Dialogues.LearningCard Reparse(string changed) =>
            Assert.Single(Assert.Single(LearningCardResponse.Parse(changed, batch, "Test")).Analysis.Cards!);
        Assert.Null(Reparse(json.Replace("\"verb\"", "\"phrasal verb\"")).Vocabulary!.PartOfSpeech);
        Assert.Equal("travel, proceed", Reparse(json.Replace("\"travel, proceed\"", "[\"travel\", \"proceed\"]")).Vocabulary!.Synonyms);
        Assert.Null(Reparse(json.Replace("\"antonyms\"", "\"opposites\"")).Vocabulary!.Antonyms);
        Assert.Null(Reparse(json.Replace("\"A1\"", "\"advanced\"")).CefrLevel);
        Assert.Throws<InvalidDataException>(() => LearningCardResponse.Parse("{\"items\":[]}", batch, "Test"));
    }

    [Theory]
    [InlineData(AiProvider.OpenAI, "https://api.openai.com/v1/chat/completions")]
    [InlineData(AiProvider.Claude, "https://api.anthropic.com/v1/messages")]
    [InlineData(AiProvider.Ollama, "http://localhost:11434/api/chat")]
    [InlineData(AiProvider.OpenAICompatible, "https://example.test/gateway/v1/chat/completions", "https://example.test/gateway/v1/")]
    public async Task AnalyzeAsync_UsesProviderProtocolAndMapsLearningCards(AiProvider provider, string destination, string? endpoint = null)
    {
        var id = Guid.NewGuid();
        var text = JsonSerializer.Serialize(new
        {
            cards = new[] { new { dialogueId = id, kind = "phrase", quote = "call back", meaning = "回電",
                usage = "用於電話", pattern = "", example = "Can I call back?", followingCues = 0, cefrLevel = "A2" } },
        });
        const string key = "synthetic-key";
        using var handler = new TestHandler(async (request, token) =>
        {
            Assert.Equal(destination, request.RequestUri!.AbsoluteUri);
            var body = await request.Content!.ReadAsStringAsync(token);
            Assert.DoesNotContain(key, body);
            using var json = JsonDocument.Parse(body);
            var root = json.RootElement;
            Assert.Equal("test-model", root.GetProperty("model").GetString());
            var messages = root.GetProperty("messages");
            using var dto = JsonDocument.Parse(messages[messages.GetArrayLength() - 1].GetProperty("content").GetString()!);
            Assert.Equal(id, dto.RootElement.GetProperty("items")[0].GetProperty("dialogueId").GetGuid());
            Assert.Equal(new[] { "sourceLanguage", "targetLanguage", "items", "before", "after" },
                dto.RootElement.EnumerateObject().Select(property => property.Name));
            if (provider == AiProvider.Claude)
            {
                Assert.Equal(key, Assert.Single(request.Headers.GetValues("x-api-key")));
                Assert.Equal("2023-06-01", Assert.Single(request.Headers.GetValues("anthropic-version")));
                Assert.Equal(2048, root.GetProperty("max_tokens").GetInt32());
                Assert.False(root.TryGetProperty("temperature", out _));
            }
            else if (provider == AiProvider.Ollama)
            {
                Assert.Null(request.Headers.Authorization);
                Assert.False(root.GetProperty("stream").GetBoolean());
                Assert.Equal(JsonValueKind.Object, root.GetProperty("format").ValueKind);
                var options = root.GetProperty("options");
                Assert.Equal(2048, options.GetProperty("num_predict").GetInt32());
                Assert.Equal(8192, options.GetProperty("num_ctx").GetInt32());
                Assert.Equal(0.2m, options.GetProperty("temperature").GetDecimal());
            }
            else
            {
                Assert.Equal(key, request.Headers.Authorization!.Parameter);
                Assert.Equal("Bearer", request.Headers.Authorization.Scheme);
                Assert.Equal(2048, root.GetProperty(provider == AiProvider.OpenAI ? "max_completion_tokens" : "max_tokens").GetInt32());
                Assert.Equal(0.2m, root.GetProperty("temperature").GetDecimal());
            }

            object response = provider switch
            {
                AiProvider.Claude => new { stop_reason = "end_turn", content = new[] { new { type = "text", text } } },
                AiProvider.Ollama => new { done = true, done_reason = "stop", message = new { content = text } },
                _ => new { choices = new[] { new { finish_reason = "stop", message = new
                    { content = provider == AiProvider.OpenAICompatible
                        ? "```json\n" + text.Replace(id.ToString(), "L01").Replace("\"pattern\":\"\",", "").Replace("\"followingCues\":0,", "") + "\n```"
                        : text } } } },
            };
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(JsonSerializer.Serialize(response)) };
        });
        using var client = new HttpClient(handler);
        var settings = new MemoryAiConfigurationStore
        {
            Value = new AiConfiguration("test-model", provider == AiProvider.Ollama ? "" : key, provider: provider,
                endpoint: endpoint, options: new(MaxOutputTokens: 2048,
                    Temperature: provider == AiProvider.Claude ? null : 0.2m,
                    OllamaContextLength: provider == AiProvider.Ollama ? 8192 : null)),
        };
        var analyzer = Assert.IsType<ChatAiSubtitleAnalyzer>(await new AiAnalyzerFactory(settings, client).CreateAsync());
        var result = Assert.Single(await analyzer.AnalyzeAsync(new("en", "zh-Hant", [new(id, "I'll call back.", null)], [], [])));

        Assert.Equal(id, result.DialogueId);
        Assert.Equal("call back", Assert.Single(result.Analysis.Cards!).Quote);
        Assert.DoesNotContain(key, analyzer.CacheKey);
        Assert.DoesNotContain(destination, analyzer.CacheKey);
    }

    [Theory]
    [InlineData(HttpStatusCode.OK, "測試通過")]
    [InlineData(HttpStatusCode.NotFound, "HTTP 404")]
    [InlineData(HttpStatusCode.Forbidden, "HTTP 403: Access denied")]
    public async Task TestConnection_UsesUnsavedSettingsWithoutWritingProfile(HttpStatusCode status, string expectedMessage)
    {
        var store = new MemoryAiConfigurationStore();
        var requests = 0;
        using var client = new HttpClient(new TestHandler(async (request, token) =>
        {
            requests++;
            Assert.Equal("http://localhost:8000/v1/chat/completions", request.RequestUri!.AbsoluteUri);
            Assert.Equal("synthetic-key", request.Headers.Authorization!.Parameter);
            using var payload = JsonDocument.Parse(await request.Content!.ReadAsStringAsync(token));
            Assert.Equal("qwen38-27b", payload.RootElement.GetProperty("model").GetString());
            Assert.Equal(3072, payload.RootElement.GetProperty("max_completion_tokens").GetInt32());
            Assert.False(payload.RootElement.TryGetProperty("max_tokens", out _));
            const string body = """{"choices":[{"finish_reason":"stop","message":{"content":"{\"cards\":[]}"}}]}""";
            return new HttpResponseMessage(status) { Content = new StringContent(body) };
        }));
        var settings = new AiSettingsViewModel(store, new AiAnalyzerFactory(store, client))
        {
            Provider = AiProvider.OpenAICompatible,
            Endpoint = "http://localhost:8000",
            Model = "qwen38-27b",
            ApiKey = "synthetic-key",
            MaxOutputTokens = "3072",
            UseMaxCompletionTokens = true,
        };

        await settings.TestConnectionCommand.ExecuteAsync(null);

        Assert.Equal(1, requests);
        Assert.Contains(expectedMessage, settings.Message);
        Assert.DoesNotContain("synthetic-key", settings.Message);
        Assert.Equal(0, store.Writes);
        Assert.Null(store.Value);
    }

    [Fact]
    public async Task TestBasicChat_PreservesGatewayRouteAndSendsMinimalPayload()
    {
        const string endpoint = "https://example.test/t/account/llm-api-demo-v1/chat/completions";
        var store = new MemoryAiConfigurationStore();
        using var client = new HttpClient(new TestHandler(async (request, token) =>
        {
            Assert.Equal(endpoint, request.RequestUri!.AbsoluteUri);
            Assert.Equal("Bearer", request.Headers.Authorization!.Scheme);
            Assert.Equal("synthetic-key", request.Headers.Authorization.Parameter);
            Assert.Equal("""{"model":"qwen36-27b","messages":[{"role":"user","content":"Hello"}]}""",
                await request.Content!.ReadAsStringAsync(token));
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("""{"choices":[{"finish_reason":"stop","message":{"content":"Hello!"}}]}"""),
            };
        }));
        var settings = new AiSettingsViewModel(store, new AiAnalyzerFactory(store, client))
        {
            Provider = AiProvider.OpenAICompatible,
            Endpoint = endpoint,
            Model = "qwen36-27b",
            ApiKey = "synthetic-key",
            MaxOutputTokens = "3072",
        };

        await settings.TestBasicChatCommand.ExecuteAsync(null);

        Assert.Contains("基本聊天測試通過", settings.Message);
        Assert.Equal(0, store.Writes);
    }

    [Fact]
    public async Task TestBasicChat_ReportsWorkspaceDenialWithoutEchoingResponseDetails()
    {
        var store = new MemoryAiConfigurationStore();
        using var client = new HttpClient(new TestHandler((_, _) => Task.FromResult(new HttpResponseMessage(HttpStatusCode.Forbidden)
        {
            Content = new StringContent("""{"error":"cross_tenant_access_denied","detail":"private detail"}""",
                System.Text.Encoding.UTF8, "application/json"),
        })));
        var settings = new AiSettingsViewModel(store, new AiAnalyzerFactory(store, client))
        {
            Provider = AiProvider.OpenAICompatible,
            Endpoint = "https://example.test/v1",
            Model = "qwen36-27b",
            ApiKey = "synthetic-key",
        };

        await settings.TestBasicChatCommand.ExecuteAsync(null);

        Assert.Contains("cross_tenant_access_denied", settings.Message);
        Assert.DoesNotContain("private detail", settings.Message);
    }

    private sealed class TestHandler(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> send) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            send(request, cancellationToken);
    }
}
