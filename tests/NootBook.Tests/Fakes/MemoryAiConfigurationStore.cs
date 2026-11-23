using NootBook.Application.Analysis;

namespace NootBook.Tests.Fakes;

internal sealed class MemoryAiConfigurationStore : IAiConfigurationStore
{
    private static readonly Guid ProfileId = Guid.NewGuid();
    private IReadOnlyList<string>? additionalModels;
    private string name = "預設";
    public AiConfiguration? Value { get; set; }
    public Exception? ReadFailure { get; set; }
    public int Reads { get; private set; }
    public int Writes { get; private set; }
    public int Clears { get; private set; }

    public Task<AiConfiguration?> LoadAsync(CancellationToken cancellationToken = default)
    {
        Reads++;
        if (ReadFailure is { } failure)
        {
            return Task.FromException<AiConfiguration?>(failure);
        }

        return Task.FromResult(Value);
    }

    public async Task<IReadOnlyList<AiProfile>> ListProfilesAsync(CancellationToken cancellationToken = default)
    {
        var value = await LoadAsync(cancellationToken);
        return value is null ? [] : [new(ProfileId, name, value.Model, true, value.Provider, value.Endpoint.AbsoluteUri,
            value.GetApiKey().Length > 0, value.Options, additionalModels)];
    }

    public Task<Guid> SaveProfileAsync(Guid? id, string name, string model, string? apiKey,
        CancellationToken cancellationToken = default, AiProvider provider = AiProvider.Gemini, string? endpoint = null,
        AiAnalysisOptions? options = null, IReadOnlyList<string>? models = null)
    {
        Writes++;
        this.name = name;
        Value = new AiConfiguration(model, apiKey ?? Value?.GetApiKey() ?? "", provider: provider, endpoint: endpoint, options: options);
        additionalModels = models?.Where(candidate => candidate != Value.Model).ToArray() ?? additionalModels;
        return Task.FromResult(ProfileId);
    }

    public Task<AiConfiguration> ResolveDraftAsync(Guid? id, string model, string? apiKey, AiProvider provider,
        string? endpoint, CancellationToken cancellationToken = default, AiAnalysisOptions? options = null) =>
        Task.FromResult(new AiConfiguration(model, apiKey ?? (id is null ? null : Value?.GetApiKey()) ?? "",
            provider: provider, endpoint: endpoint, options: options));

    public Task ActivateProfileAsync(Guid? id, CancellationToken cancellationToken = default) =>
        throw new NotSupportedException();

    public Task RemoveProfileAsync(Guid id, CancellationToken cancellationToken = default)
    {
        Clears++;
        Value = null;
        return Task.CompletedTask;
    }
}
