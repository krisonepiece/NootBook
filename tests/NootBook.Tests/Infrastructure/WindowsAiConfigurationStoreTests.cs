using System.Security.Cryptography;
using System.Text;
using NootBook.Desktop.ViewModels;
using NootBook.Application.Analysis;
using NootBook.Infrastructure.Analysis;

namespace NootBook.Tests.Infrastructure;

public sealed class WindowsAiConfigurationStoreTests : IDisposable
{
    private readonly string root = Path.Combine(Path.GetTempPath(), "nootbook-dpapi-" + Guid.NewGuid().ToString("N"));

    [Fact]
    public async Task SaveAsync_SyntheticCredentials_RoundTripsOnlyAsCiphertext()
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        var path = Path.Combine(root, "settings.dpapi");
        var store = new WindowsAiConfigurationStore(path);
        Assert.Null(await store.LoadAsync());
        var configuration = new AiConfiguration("gemini-synthetic-model", "synthetic-not-a-real-secret");

        var id = await store.SaveProfileAsync(null, "Synthetic", configuration.Model, configuration.GetApiKey());

        Assert.DoesNotContain(configuration.GetApiKey(), Encoding.UTF8.GetString(await File.ReadAllBytesAsync(path)));
        var loaded = (await store.LoadAsync())!;
        Assert.Equal(configuration.Model, loaded.Model);
        Assert.Equal(configuration.GetApiKey(), loaded.GetApiKey());
        Assert.DoesNotContain(configuration.GetApiKey(), configuration.ToString());
        Assert.DoesNotContain(configuration.GetApiKey(), System.Text.Json.JsonSerializer.Serialize(configuration));
        Assert.Single(Directory.EnumerateFiles(root, "*.dpapi"));
        Assert.Empty(Directory.EnumerateFiles(root, "*.tmp"));
        await store.RemoveProfileAsync(id);
        Assert.Null(await store.LoadAsync());
    }

    [Fact]
    public async Task Profiles_CanBeSelectedDisabledAndRemoved()
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        Directory.CreateDirectory(root);
        var path = Path.Combine(root, "settings.dpapi");
        var store = new WindowsAiConfigurationStore(path);
        var settings = new AiSettingsViewModel(store);
        using var client = new HttpClient();
        var factory = new AiAnalyzerFactory(store, client);

        await settings.LoadAsync();
        settings.NewProfileCommand.Execute(null);
        settings.ProfileName = "First";
        settings.Model = "gemini-first";
        settings.ApiKey = "synthetic-first";
        await settings.SaveCommand.ExecuteAsync(null);
        await settings.ActivateCommand.ExecuteAsync(null);
        var first = Assert.Single(settings.Profiles);
        Assert.True(first.IsActive);
        Assert.Empty(settings.ApiKey);
        Assert.Equal("synthetic-first", (await store.LoadAsync())!.GetApiKey());

        settings.NewProfileCommand.Execute(null);
        settings.ProfileName = "Second";
        settings.Model = "gemini-second";
        settings.ApiKey = "synthetic-second";
        await settings.SaveCommand.ExecuteAsync(null);
        Assert.Empty(settings.ApiKey);
        Assert.Equal(2, settings.Profiles.Count);
        Assert.Contains("gemini-first", Assert.IsType<GeminiAiSubtitleAnalyzer>(await factory.CreateAsync()).CacheKey);
        var second = Assert.IsType<AiProfile>(settings.SelectedProfile);
        Assert.False(second.IsActive);
        await settings.ActivateCommand.ExecuteAsync(null);

        var reopened = new WindowsAiConfigurationStore(path);
        var active = (await reopened.LoadAsync())!;
        Assert.Equal("Second", active.ProfileName);
        Assert.Equal("synthetic-second", active.GetApiKey());
        Assert.Contains("gemini-second", Assert.IsType<GeminiAiSubtitleAnalyzer>(await factory.CreateAsync()).CacheKey);
        Assert.DoesNotContain("synthetic-second", System.Text.Json.JsonSerializer.Serialize(await reopened.ListProfilesAsync()));

        await settings.DisableAnalysisCommand.ExecuteAsync(null);
        Assert.Null(await factory.CreateAsync());
        Assert.Equal(2, settings.Profiles.Count);
        await settings.ActivateCommand.ExecuteAsync(null);
        settings.RequestClearCommand.Execute(null);
        await settings.ConfirmClearCommand.ExecuteAsync(null);
        Assert.Null(await reopened.LoadAsync());
        Assert.Equal(first.Id, Assert.Single(await reopened.ListProfilesAsync()).Id);
        await settings.ActivateCommand.ExecuteAsync(null);
        Assert.Equal("synthetic-first", (await reopened.LoadAsync())!.GetApiKey());
    }

    [Fact]
    public async Task Models_ExistingProfileCanShareItsSavedKeyAcrossModelsWithoutChangingDefault()
    {
        if (!OperatingSystem.IsWindows())
            return;

        var path = Path.Combine(root, "settings.dpapi");
        var store = new WindowsAiConfigurationStore(path);
        var id = await store.SaveProfileAsync(null, "Gemini", "gemini-primary", "synthetic-shared-key");
        var viewModel = new AiSettingsViewModel(store);
        await viewModel.LoadAsync();
        Assert.Equal("gemini-primary", Assert.Single(viewModel.Models));

        Assert.Null(viewModel.AddModels(["gemini-backup", "gemini-extra"]));
        await viewModel.SaveCommand.ExecuteAsync(null);

        var reopened = new WindowsAiConfigurationStore(path);
        var profile = Assert.Single(await reopened.ListProfilesAsync());
        Assert.Equal(id, profile.Id);
        Assert.Equal(new[] { "gemini-primary", "gemini-backup", "gemini-extra" }, profile.Models);
        var selected = await reopened.ResolveDraftAsync(id, "gemini-backup", null, profile.Provider, profile.Endpoint);
        Assert.Equal("gemini-backup", selected.Model);
        Assert.Equal("synthetic-shared-key", selected.GetApiKey());
        Assert.Equal("gemini-primary", (await reopened.LoadAsync())!.Model);
        Assert.DoesNotContain("synthetic-shared-key", System.Text.Json.JsonSerializer.Serialize(profile));
    }

    [Fact]
    public async Task SaveProfileAsync_EndpointChangeRequiresFreshKeyOrExplicitClear()
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        var store = new WindowsAiConfigurationStore(Path.Combine(root, "settings.dpapi"));
        const string first = "https://first.example/v1/chat/completions";
        const string second = "http://192.0.2.10:11434/v1/chat/completions";
        var id = await store.SaveProfileAsync(null, "Custom", "model", "synthetic-key",
            provider: AiProvider.OpenAICompatible, endpoint: first);
        await Assert.ThrowsAsync<ArgumentException>(() => store.SaveProfileAsync(id, "Custom", "model", null,
            provider: AiProvider.OpenAICompatible, endpoint: "https://second.example/v1/chat/completions"));
        Assert.Equal(first, (await store.LoadAsync())!.Endpoint.AbsoluteUri);

        var options = new AiAnalysisOptions(BatchSize: 8, MaxPromptTokens: 4000, MaxOutputTokens: 2000,
            TimeoutSeconds: 300, Temperature: 0.2m, UseMaxCompletionTokens: true);
        await store.SaveProfileAsync(id, "Custom", "model", "",
            provider: AiProvider.OpenAICompatible, endpoint: second, options: options);
        var saved = (await store.LoadAsync())!;
        Assert.Equal(AiProvider.OpenAICompatible, saved.Provider);
        Assert.Equal(second, saved.Endpoint.AbsoluteUri);
        Assert.Empty(saved.GetApiKey());
        Assert.Equal(options, saved.Options);
        Assert.False(Assert.Single(await store.ListProfilesAsync()).HasKey);
    }

    [Fact]
    public async Task LoadAsync_CorruptEncryptedFile_ThrowsInsteadOfReturningMissingSettings()
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        Directory.CreateDirectory(root);
        var path = Path.Combine(root, "settings.dpapi");
        await File.WriteAllTextAsync(path, "not-dpapi");

        await Assert.ThrowsAsync<CryptographicException>(() => new WindowsAiConfigurationStore(path).LoadAsync());
    }

    [Fact]
    public async Task SaveAsync_Cancelled_KeepsPriorConfigurationAndCleansTemporaryFile()
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        var path = Path.Combine(root, "settings.dpapi");
        var store = new WindowsAiConfigurationStore(path);
        var id = await store.SaveProfileAsync(null, "Original", "gemini-original", "synthetic-original");
        using var cancellation = new CancellationTokenSource();
        await cancellation.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            store.SaveProfileAsync(id, "New", "gemini-new", "synthetic-new", cancellation.Token));

        Assert.Equal("gemini-original", (await store.LoadAsync())!.Model);
        Assert.Empty(Directory.EnumerateFiles(root, "*.tmp"));
    }

    public void Dispose()
    {
        if (Directory.Exists(root))
        {
            Directory.Delete(root, recursive: true);
        }
    }
}
