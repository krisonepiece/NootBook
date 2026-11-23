using NootBook.Application.Analysis;

namespace NootBook.Tests.Fakes;

internal sealed class AutomaticRecordingFactory(MemoryAiConfigurationStore store) : IAiAnalyzerFactory
{
    public int Calls { get; private set; }

    public async Task<IAiSubtitleAnalyzer?> CreateAsync(CancellationToken cancellationToken = default) =>
        await store.LoadAsync(cancellationToken) is { } config ? Create(config) : null;

    public IAiSubtitleAnalyzer Create(AiConfiguration configuration)
    {
        Calls++;
        return new RemoteRecordingAnalyzer(configuration.Model);
    }

    private sealed class RemoteRecordingAnalyzer(string model) : IAiSubtitleAnalyzer
    {
        private readonly RecordingAnalyzer inner = new();

        public string CacheKey => $"gemini:{model}:generate-content-v1:prompt-v1";

        public Task<IReadOnlyList<DialogueAnalysisResult>> AnalyzeAsync(SubtitleAnalysisBatch batch, CancellationToken cancellationToken = default) =>
            inner.AnalyzeAsync(batch, cancellationToken);
    }
}
