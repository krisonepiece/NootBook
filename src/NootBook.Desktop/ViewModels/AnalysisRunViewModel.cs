using System.Security.Cryptography;
using System.Text.Json;
using CommunityToolkit.Mvvm.ComponentModel;
using NootBook.Application.Analysis;
using NootBook.Application.Notebooks.BuildNotebook;
using NootBook.Desktop.Services;
using NootBook.Domain.Dialogues;
using NootBook.Infrastructure.Analysis;

namespace NootBook.Desktop.ViewModels;

/// <summary>Displays automatic provider selection and the scope of the next build.</summary>
/// <param name="factory">Selects the analyzer from current saved settings.</param>
/// <param name="configurationStore">Reads the saved model without displaying saved credentials.</param>
/// <param name="createHandler">Composes the common build use case.</param>
/// <param name="scope">Human-readable maximum scope of this operation.</param>
public partial class AnalysisRunViewModel(
    IAiAnalyzerFactory factory,
    IAiConfigurationStore configurationStore,
    Func<IAiSubtitleAnalyzer, BuildNotebookHandler> createHandler,
    string scope) : ViewModelBase
{
    /// <summary>Provider batch size, with at most two context lines per side.</summary>
    public const int RemoteBatchSize = AiAnalysisOptions.DefaultBatchSize;

    /// <summary>Settings for the current provider snapshot.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(BatchDescription))]
    public partial AiAnalysisOptions Options { get; private set; } = new();

    /// <summary>Current batch limit and context disclosure.</summary>
    public string BatchDescription => string.Format(UiStrings.Get("UiAnalysisBatchDescription"), Options.BatchSize ?? RemoteBatchSize) +
        (Options.MaxPromptTokens is { } limit ? string.Format(UiStrings.Get("UiAnalysisTokenLimit"), limit) : "");

    /// <summary>Maximum scope of the operation.</summary>
    public string Scope { get; } = scope;

    /// <summary>Whether the current configuration selects a configured AI service.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Header))]
    public partial bool UsesProvider { get; private set; }

    /// <summary>Selected provider label.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Header))]
    public partial string? ProviderName { get; private set; }

    /// <summary>Destination disclosed before the analysis runs.</summary>
    [ObservableProperty]
    public partial string? Destination { get; private set; }

    /// <summary>Saved model shown to the user.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Header))]
    public partial string Model { get; private set; } = AiConfiguration.DefaultModel;

    /// <summary>Display name of the active profile.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Header))]
    public partial string? ProfileName { get; private set; }

    /// <summary>Settings errors, never credentials.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Header))]
    public partial string? Message { get; set; }

    /// <summary>Always-visible provider status, including when the disclosure is collapsed.</summary>
    public string Header => Message is not null
        ? UiStrings.Get("UiAiSettingsReadFailedHeader")
        : UsesProvider
            ? string.Format(UiStrings.Get("UiAnalysisProviderHeader"), ProviderName, Model, ProfileName ?? UiStrings.Get("UiAiSavedSettings"))
            : UiStrings.Get("UiAiDisabledHeader");

    /// <summary>Loads the saved model and provider status without displaying credentials or sending text.</summary>
    /// <param name="cancellationToken">Cancels configuration access.</param>
    /// <returns>Completion of the local settings read.</returns>
    public async Task LoadAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            await ReadAsync(cancellationToken);
        }
        catch (Exception exception) when (exception is IOException or InvalidDataException or UnauthorizedAccessException
            or CryptographicException or JsonException or ArgumentException or PlatformNotSupportedException)
        {
            UsesProvider = false;
            Message = string.Format(UiStrings.Get("UiAiSettingsReadFailed"), UiStrings.ErrorDetail(exception));
        }
    }

    /// <summary>Reads the latest settings and composes the automatically selected analyzer.</summary>
    /// <param name="cancellationToken">Cancels configuration access.</param>
    /// <returns>The configured build handler, or null when no provider is active.</returns>
    public async Task<BuildNotebookHandler?> CreateHandlerAsync(CancellationToken cancellationToken)
    {
        var configuration = await ReadAsync(cancellationToken);
        return configuration is null ? null : createHandler(factory.Create(configuration));
    }

    internal async Task<LearningCard?> DraftStudyCardAsync(AiProfile profile, string model, string original,
        string sourceLanguage, string targetLanguage, CancellationToken cancellationToken)
    {
        var configuration = await ResolveProfileAsync(profile, model, cancellationToken);
        return await StudyCardDraftGenerator.GenerateAsync(factory.Create(configuration), original, sourceLanguage,
            targetLanguage, configuration.Options.MaxPromptTokens, cancellationToken);
    }

    internal Task<IReadOnlyList<AiProfile>> ListProfilesAsync(CancellationToken cancellationToken) =>
        configurationStore.ListProfilesAsync(cancellationToken);

    /// <summary>Whether an AI provider is active, so explanations can be requested.</summary>
    internal async Task<bool> CanExplainAsync(CancellationToken cancellationToken) =>
        await configurationStore.LoadAsync(cancellationToken) is { } configuration && factory.Create(configuration) is ISubtitleExplanationProvider;

    /// <summary>Returns a cached explanation, or requests and caches one. Null when no AI provider is active.</summary>
    internal async Task<SubtitleExplanation?> ExplainSubtitleAsync(SubtitleExplanationRequest request, ISubtitleExplanationCache cache,
        bool refresh, CancellationToken cancellationToken)
    {
        var configuration = await configurationStore.LoadAsync(cancellationToken);
        if (configuration is null || factory.Create(configuration) is not ISubtitleExplanationProvider provider)
            return null;
        if (!refresh && await cache.FindAsync(request, configuration.Model, cancellationToken) is { } cached)
            return cached;
        if (configuration.Options.MaxPromptTokens is { } limit && SubtitlePromptBudget.Estimate(request) > limit)
            throw new UiException("UiVideoExplainTooLong");
        cancellationToken.ThrowIfCancellationRequested();
        var explanation = await provider.ExplainAsync(request, cancellationToken);
        await cache.SaveAsync(request, configuration.Model, explanation, CancellationToken.None);
        return explanation;
    }

    internal AiSettingsViewModel CreateSettings() => new(configurationStore, factory);

    internal async Task<(ISubtitleTranslationProvider Provider, int? MaxPromptTokens)> CreateTranslationProviderAsync(
        AiProfile profile, string model, string directory, CancellationToken cancellationToken)
    {
        var configuration = await ResolveProfileAsync(profile, model, cancellationToken);
        var analyzer = factory.Create(configuration);
        return analyzer is ISubtitleTranslationProvider provider
            ? (new CheckpointedSubtitleTranslationProvider(provider, directory, $"{profile.Id}:{analyzer.CacheKey}"),
                configuration.Options.MaxPromptTokens)
            : throw new UiException("UiSuggestionsNeedProvider");
    }

    internal async Task<ConfirmedAnalysis> PrepareRunAsync(AiProfile profile, string model, BuildNotebookRequest request,
        CancellationToken cancellationToken)
    {
        var configuration = await ResolveProfileAsync(profile, model, cancellationToken);
        var handler = createHandler(factory.Create(configuration));
        request = request with
        {
            BatchSize = configuration.Options.BatchSize ?? RemoteBatchSize,
            MaxPromptTokens = configuration.Options.MaxPromptTokens,
        };
        var estimate = await handler.EstimateAnalysisAsync(request, cancellationToken);
        return new(handler, request, estimate);
    }

    private Task<AiConfiguration> ResolveProfileAsync(AiProfile profile, string model, CancellationToken cancellationToken) =>
        configurationStore.ResolveDraftAsync(profile.Id, model, null, profile.Provider, profile.Endpoint,
            cancellationToken, profile.Options);

    private async Task<AiConfiguration?> ReadAsync(CancellationToken cancellationToken)
    {
        var configuration = await configurationStore.LoadAsync(cancellationToken);
        Model = configuration?.Model ?? AiConfiguration.DefaultModel;
        ProfileName = configuration?.ProfileName;
        ProviderName = configuration?.Provider.ToString();
        Destination = configuration?.Endpoint.AbsoluteUri;
        UsesProvider = configuration is not null;
        Options = configuration?.Options ?? new();
        Message = null;
        return configuration;
    }
}

/// <summary>Frozen model configuration and request reviewed before submission.</summary>
internal sealed record ConfirmedAnalysis(BuildNotebookHandler Handler, BuildNotebookRequest Request, AnalysisEstimate Estimate);
