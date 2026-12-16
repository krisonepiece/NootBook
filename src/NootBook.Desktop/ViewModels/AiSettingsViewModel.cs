using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using NootBook.Application.Analysis;
using NootBook.Desktop.Services;

namespace NootBook.Desktop.ViewModels;

/// <summary>Manages local AI profiles. Stored credentials are never copied into the form.</summary>
/// <param name="store">Encrypted configuration storage.</param>
/// <param name="analyzers">Creates the same analyzer used for notebook builds.</param>
public partial class AiSettingsViewModel(IAiConfigurationStore store, IAiAnalyzerFactory? analyzers = null) : ViewModelBase
{
    /// <summary>Saved profiles without their credentials.</summary>
    [ObservableProperty]
    public partial IReadOnlyList<AiProfile> Profiles { get; private set; } = [];

    /// <summary>The profile being edited, or null for a new profile.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSavedKey))]
    [NotifyCanExecuteChangedFor(nameof(ActivateCommand))]
    [NotifyCanExecuteChangedFor(nameof(RequestClearCommand))]
    public partial AiProfile? SelectedProfile { get; set; }

    /// <summary>Name shown in the active profile indicator.</summary>
    [ObservableProperty]
    public partial string ActiveProfileLabel { get; private set; } = UiStrings.Get("UiAiProfileLoading");

    private Guid? activeProfileId;

    /// <summary>Editable name for this profile.</summary>
    [ObservableProperty]
    public partial string ProfileName { get; set; } = "";

    /// <summary>Default model for this profile.</summary>
    [ObservableProperty]
    public partial string Model { get; set; } = AiConfiguration.DefaultModel;

    /// <summary>Models that share the selected connection.</summary>
    public ObservableCollection<string> Models { get; } = [];

    private static readonly string[] GeminiModelSuggestions =
        [AiConfiguration.DefaultModel, "gemini-3.1-flash-lite", "gemini-3.8-flash"];

    internal IReadOnlyList<string> AvailableModelSuggestions => Provider == AiProvider.Gemini
        ? GeminiModelSuggestions.Where(model => !Models.Contains(model)).ToArray() : [];

    /// <summary>Protocols shown when creating a profile.</summary>
    public IReadOnlyList<AiProvider> Providers { get; } = Enum.GetValues<AiProvider>();

    /// <summary>Protocol for the profile being edited.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(UsesEditableEndpoint))]
    [NotifyPropertyChangedFor(nameof(AllowsEmptyKey))]
    [NotifyPropertyChangedFor(nameof(IsCompatibleProvider))]
    [NotifyPropertyChangedFor(nameof(IsOllamaProvider))]
    [NotifyPropertyChangedFor(nameof(ShowsTemperature))]
    public partial AiProvider Provider { get; set; }

    /// <summary>Full endpoint for local and compatible servers.</summary>
    [ObservableProperty]
    public partial string? Endpoint { get; set; }

    /// <summary>Whether the protocol lets the user specify an endpoint.</summary>
    public bool UsesEditableEndpoint => Provider is AiProvider.Ollama or AiProvider.OpenAICompatible;

    /// <summary>Whether the server can run without a key.</summary>
    public bool AllowsEmptyKey => UsesEditableEndpoint;

    /// <summary>Whether to show the compatible output limit field selector.</summary>
    public bool IsCompatibleProvider => Provider == AiProvider.OpenAICompatible;

    /// <summary>Whether to show native Ollama settings.</summary>
    public bool IsOllamaProvider => Provider == AiProvider.Ollama;

    /// <summary>Whether optional sampling temperature is available.</summary>
    public bool ShowsTemperature => Provider != AiProvider.Claude;

    /// <summary>Maximum subtitles per request.</summary>
    [ObservableProperty]
    public partial string? BatchSize { get; set; }

    /// <summary>Estimated input token budget.</summary>
    [ObservableProperty]
    public partial string? MaxPromptTokens { get; set; }

    /// <summary>Optional output token limit.</summary>
    [ObservableProperty]
    public partial string? MaxOutputTokens { get; set; }

    /// <summary>Optional HTTP attempt timeout.</summary>
    [ObservableProperty]
    public partial string? TimeoutSeconds { get; set; }

    /// <summary>Optional sampling temperature.</summary>
    [ObservableProperty]
    public partial string? Temperature { get; set; }

    /// <summary>Optional Ollama context size.</summary>
    [ObservableProperty]
    public partial string? OllamaContextLength { get; set; }

    /// <summary>Output limit field used by a compatible endpoint.</summary>
    [ObservableProperty]
    public partial bool UseMaxCompletionTokens { get; set; }

    /// <summary>Whether the advanced analysis fields are shown; opens by itself when the profile sets any of them.</summary>
    [ObservableProperty]
    public partial bool IsAdvancedExpanded { get; set; }

    /// <summary>Whether to clear the saved key on save.</summary>
    [ObservableProperty]
    public partial bool ClearSavedKey { get; set; }

    /// <summary>New masked secret, cleared when the profile changes, after saving, or on leaving the page.</summary>
    [ObservableProperty]
    public partial string ApiKey { get; set; } = "";

    /// <summary>Whether the selected profile already has a key.</summary>
    public bool HasSavedKey => SelectedProfile?.HasKey == true;

    /// <summary>Status or storage error.</summary>
    [ObservableProperty]
    public partial string? Message { get; private set; }

    /// <summary>True while reading or writing settings.</summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(SaveCommand))]
    [NotifyCanExecuteChangedFor(nameof(TestConnectionCommand))]
    [NotifyCanExecuteChangedFor(nameof(TestBasicChatCommand))]
    [NotifyCanExecuteChangedFor(nameof(ActivateCommand))]
    [NotifyCanExecuteChangedFor(nameof(DisableAnalysisCommand))]
    [NotifyCanExecuteChangedFor(nameof(RequestClearCommand))]
    [NotifyCanExecuteChangedFor(nameof(ConfirmClearCommand))]
    public partial bool IsBusy { get; private set; }

    /// <summary>Requires a second action to remove a saved profile.</summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ConfirmClearCommand))]
    public partial bool IsClearConfirmationVisible { get; private set; }

    /// <summary>Loads saved profiles and selects the active profile for editing.</summary>
    public Task LoadAsync()
    {
        ActiveProfileLabel = UiStrings.Get("UiAiProfileUnreadable");
        return RunAsync("UiAiProfileLoadFailed", () => RefreshAsync());
    }

    partial void OnSelectedProfileChanged(AiProfile? value) => ShowProfile(value);

    partial void OnProviderChanged(AiProvider value)
    {
        ShowModels(value == AiProvider.Gemini ? [AiConfiguration.DefaultModel] : []);
        Endpoint = value == AiProvider.Ollama ? AiConfiguration.DefaultOllamaEndpoint : null;
        ApiKey = "";
        ClearSavedKey = false;
    }

    private void ShowProfile(AiProfile? profile)
    {
        ProfileName = profile?.Name ?? "";
        Provider = profile?.Provider ?? AiProvider.Gemini;
        ShowModels(profile?.Models ?? [AiConfiguration.DefaultModel]);
        Endpoint = profile?.Endpoint;
        ApiKey = "";
        ClearSavedKey = false;
        ShowOptions(profile?.Options);
        IsClearConfirmationVisible = false;
        Message = null;
    }

    private void ShowModels(IReadOnlyList<string> models)
    {
        Models.Clear();
        foreach (var model in models)
            Models.Add(model);
        Model = Models.FirstOrDefault() ?? "";
    }

    internal string? AddModels(IEnumerable<string> modelIds)
    {
        string[] additions;
        try
        {
            additions = modelIds.Select(id => AiConfiguration.NormalizeModel(id, Provider))
                .Distinct(StringComparer.Ordinal).ToArray();
        }
        catch (ArgumentException)
        {
            return UiStrings.Get("UiAiInvalidModel");
        }

        if (additions.Length == 0)
            return UiStrings.Get("UiAiSelectModels");
        if (additions.Any(Models.Contains))
            return UiStrings.Get("UiAiDuplicateModel");

        var wasEmpty = Models.Count == 0;
        foreach (var model in additions)
            Models.Add(model);
        if (wasEmpty)
            Model = additions[0];
        Message = null;
        return null;
    }

    [RelayCommand]
    private void RemoveModel(string? model)
    {
        var wasDefault = model == Model;
        if (model is not null && Models.Remove(model) && wasDefault)
            Model = Models.FirstOrDefault() ?? "";
    }

    [RelayCommand]
    private void NewProfile()
    {
        SelectedProfile = null;
        ShowProfile(null);
    }

    private bool CanSave => !IsBusy;
    private bool CanTestConnection => !IsBusy && analyzers is not null;

    [RelayCommand(CanExecute = nameof(CanTestConnection), IncludeCancelCommand = true)]
    private Task TestBasicChatAsync(CancellationToken cancellationToken) => RunAsync("UiAiBasicTestFailed", async () =>
    {
        if (analyzers is null || !IsCompatibleProvider)
            return;

        Message = UiStrings.Get("UiAiChatTesting");
        var configuration = await store.ResolveDraftAsync(SelectedProfile?.Id, Model, DraftKey, Provider, Endpoint,
            cancellationToken, new AiAnalysisOptions(TimeoutSeconds: ReadInt(TimeoutSeconds, "UiAiTimeout")));
        if (analyzers.Create(configuration) is IChatConnectionProbe probe)
        {
            await probe.ProbeAsync(cancellationToken);
            Message = string.Format(UiStrings.Get("UiAiChatTestPassed"), configuration.Model);
        }
    });
    private bool CanActivate => !IsBusy && SelectedProfile is { IsActive: false };
    private bool CanDisableAnalysis => !IsBusy && activeProfileId is not null;
    private bool CanRequestClear => !IsBusy && SelectedProfile is not null;
    private bool CanConfirmClear => CanRequestClear && IsClearConfirmationVisible;

    [RelayCommand(CanExecute = nameof(CanSave))]
    private Task SaveAsync() => RunAsync("UiAiProfileSaveFailed", async () =>
    {
        IsClearConfirmationVisible = false;
        var id = await store.SaveProfileAsync(SelectedProfile?.Id, ProfileName, Model, DraftKey,
            provider: Provider, endpoint: Endpoint, options: ReadOptions(), models: Models.ToArray());
        ApiKey = "";
        await RefreshAsync(id);
        Message = UiStrings.Get("UiAiSettingsEncrypted");
    });

    private string? DraftKey => string.IsNullOrWhiteSpace(ApiKey) ? (ClearSavedKey && AllowsEmptyKey ? "" : null) : ApiKey;

    private void ShowOptions(AiAnalysisOptions? options)
    {
        BatchSize = options?.BatchSize?.ToString();
        MaxPromptTokens = options?.MaxPromptTokens?.ToString();
        MaxOutputTokens = options?.MaxOutputTokens?.ToString();
        TimeoutSeconds = options?.TimeoutSeconds?.ToString();
        Temperature = options?.Temperature?.ToString();
        OllamaContextLength = options?.OllamaContextLength?.ToString();
        UseMaxCompletionTokens = options?.UseMaxCompletionTokens == true;
        IsAdvancedExpanded = options is { } set && (set.BatchSize ?? set.MaxPromptTokens ?? set.MaxOutputTokens ?? set.TimeoutSeconds
            ?? set.OllamaContextLength) is not null || options?.Temperature is not null || UseMaxCompletionTokens;
    }

    private AiAnalysisOptions ReadOptions()
    {
        decimal? temperature = null;
        if (ShowsTemperature && !string.IsNullOrWhiteSpace(Temperature))
        {
            if (!decimal.TryParse(Temperature.Trim(), System.Globalization.NumberStyles.AllowDecimalPoint |
                System.Globalization.NumberStyles.AllowLeadingSign, System.Globalization.CultureInfo.CurrentCulture, out var value))
                throw new UiException("UiAiNumberRequired", "UiAiTemperatureLabel");
            temperature = value;
        }

        return new(ReadInt(BatchSize, "UiAiBatchSize"), ReadInt(MaxPromptTokens, "UiAiInputLimit"),
            ReadInt(MaxOutputTokens, "UiAiOutputLimit"), ReadInt(TimeoutSeconds, "UiAiTimeout"), temperature,
            IsCompatibleProvider && UseMaxCompletionTokens, IsOllamaProvider ? ReadInt(OllamaContextLength, "UiAiOllamaContext") : null);
    }

    private static int? ReadInt(string? text, string labelKey)
    {
        if (string.IsNullOrWhiteSpace(text))
            return null;
        return int.TryParse(text, out var value) ? value : throw new UiException("UiAiIntegerRequired", labelKey);
    }

    [RelayCommand(CanExecute = nameof(CanTestConnection), IncludeCancelCommand = true)]
    private Task TestConnectionAsync(CancellationToken cancellationToken) => RunAsync("UiAiTestFailed", async () =>
    {
        if (analyzers is null)
        {
            return;
        }

        Message = UiStrings.Get("UiAiFormatTesting");
        var configuration = await store.ResolveDraftAsync(SelectedProfile?.Id, Model, DraftKey, Provider, Endpoint, cancellationToken, ReadOptions());
        var analyzer = analyzers.Create(configuration);
        var id = Guid.NewGuid();
        var batch = new SubtitleAnalysisBatch("en", "zh-Hant",
            [new(id, "We finally got the ball rolling.", "我們終於開始行動了。")], [], []);
        if (configuration.Options.MaxPromptTokens is { } limit && SubtitlePromptBudget.Estimate(batch) > limit)
            throw new ArgumentException("The test subtitles and prompt exceed the estimated input token limit. Raise the limit and test again.");
        try
        {
            var results = await analyzer.AnalyzeAsync(batch, cancellationToken);
            AnalysisResultValidator.Validate([id], results);
        }
        catch (AiExpressionValidationException)
        {
            throw new InvalidDataException("The endpoint is reachable, but the suggested expressions do not match the source text.");
        }

        Message = string.Format(UiStrings.Get("UiAiFormatTestPassed"), configuration.Provider, configuration.Model);
    });

    [RelayCommand(CanExecute = nameof(CanActivate))]
    private Task ActivateAsync() => SelectedProfile is { } profile ? SetActiveAsync(profile.Id) : Task.CompletedTask;

    [RelayCommand(CanExecute = nameof(CanDisableAnalysis))]
    private Task DisableAnalysisAsync() => SetActiveAsync(null);

    private Task SetActiveAsync(Guid? id) => RunAsync("UiAiActivationFailed", async () =>
    {
        var selectedId = SelectedProfile?.Id;
        await store.ActivateProfileAsync(id);
        await RefreshAsync(selectedId);
        Message = id is null ? UiStrings.Get("UiAiDisabledStatus") : string.Format(UiStrings.Get("UiAiProfileWillBeUsed"), ActiveProfileLabel);
    });

    [RelayCommand(CanExecute = nameof(CanRequestClear))]
    private void RequestClear() => IsClearConfirmationVisible = true;

    [RelayCommand]
    private void CancelClear() => IsClearConfirmationVisible = false;

    [RelayCommand(CanExecute = nameof(CanConfirmClear))]
    private Task ConfirmClearAsync()
    {
        if (!CanConfirmClear || SelectedProfile is not { } profile)
        {
            return Task.CompletedTask;
        }

        return RunAsync("UiAiRemovalFailed", async () =>
        {
            await store.RemoveProfileAsync(profile.Id);
            await RefreshAsync();
            Message = string.Format(UiStrings.Get("UiAiProfileRemoved"), profile.Name);
        });
    }

    private async Task RefreshAsync(Guid? selectedId = null)
    {
        var profiles = await store.ListProfilesAsync();
        var active = profiles.FirstOrDefault(profile => profile.IsActive);
        Profiles = profiles;
        activeProfileId = active?.Id;
        ActiveProfileLabel = active is null ? UiStrings.Get("UiAiDisabled") : $"{active.Name} · {active.Provider} / {active.Model}";
        SelectedProfile = profiles.FirstOrDefault(profile => profile.Id == selectedId) ?? active ?? profiles.FirstOrDefault();
        ShowProfile(SelectedProfile);
    }

    private async Task RunAsync(string errorKey, Func<Task> action)
    {
        if (IsBusy)
        {
            return;
        }

        IsBusy = true;
        try
        {
            await action();
        }
        catch (OperationCanceledException)
        {
            Message = UiStrings.Get("UiAiTestCancelled");
        }
        catch (Exception exception)
        {
            Message = string.Format(UiStrings.Get(errorKey), UiStrings.ErrorDetail(exception));
            DesktopDiagnostics.Failure(Message, exception);
        }
        finally
        {
            IsBusy = false;
        }
    }
}
