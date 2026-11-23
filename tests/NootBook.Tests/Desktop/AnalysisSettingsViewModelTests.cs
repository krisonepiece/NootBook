using NootBook.Application.Analysis;
using NootBook.Application.Notebooks.BuildNotebook;
using NootBook.Desktop.Services;
using NootBook.Desktop.ViewModels;
using NootBook.Domain.Notebooks;
using NootBook.Infrastructure.Analysis;
using NootBook.Infrastructure.Persistence;
using NootBook.Infrastructure.Subtitles;
using NootBook.Package.Sqlite;
using NootBook.Tests.Fakes;

namespace NootBook.Tests.Desktop;

public sealed class AnalysisSettingsViewModelTests : IDisposable
{
    private readonly string root = Path.Combine(Path.GetTempPath(), "nootbook-ai-ui-" + Guid.NewGuid().ToString("N"));

    [Fact]
    public void NewNotebookCommand_SavedKey_OpensBlankFormWithoutReadingProvider()
    {
        var settings = new MemoryAiConfigurationStore { Value = new("gemini-synthetic", "synthetic-secret") };
        using var services = new AppServices(settings);
        var shell = new MainWindowViewModel(services);

        shell.NewNotebookCommand.Execute(null);

        var creation = Assert.IsType<NewNotebookViewModel>(shell.CurrentPage);
        Assert.False(creation.ImportSubtitles);
        Assert.False(creation.ShowSubtitleInputs);
        creation.Title = "Synthetic";
        Assert.EndsWith(Path.Combine("NootBook", "Synthetic"), creation.SuggestedWorkDirectory);
        Assert.True(creation.BuildCommand.CanExecute(null));
        Assert.Equal(0, settings.Reads);
        Assert.Equal(0, settings.Writes);
        Assert.False(Directory.Exists(root));

    }

    [Fact]
    public async Task BuildCommand_SavesSelectedLanguageAndNormalizesCustomTag()
    {
        var settings = new MemoryAiConfigurationStore();
        using var services = new AppServices(settings, new JsonLibraryStore(Path.Combine(root, "library.json")));
        var shell = new MainWindowViewModel(services);
        shell.NewNotebookCommand.Execute(null);

        var creation = Assert.IsType<NewNotebookViewModel>(shell.CurrentPage);
        Assert.Equal("en", creation.SelectedSourceLanguage.Tag);
        Assert.Equal("zh-Hant", creation.SelectedTargetLanguage.Tag);
        creation.Title = "Synthetic";
        creation.WorkDirectory = Path.Combine(root, "work");
        creation.SelectedSourceLanguage = Assert.Single(creation.Languages, language => language.Tag == "ja");
        creation.SelectedTargetLanguage = Assert.Single(creation.Languages, language => language.Tag is null);
        Assert.True(creation.UsesCustomTargetLanguage);
        creation.CustomTargetLanguage = "en-gb";

        await creation.BuildCommand.ExecuteAsync(null);

        var notebook = Assert.IsType<NotebookViewModel>(shell.CurrentPage);
        Assert.Equal("ja", notebook.Snapshot.SourceLanguage);
        Assert.Equal("en-GB", notebook.Snapshot.TargetLanguage);

        Assert.NotNull(notebook.AddSubtitleSource);
        notebook.AddSubtitleSource();
        var subtitleForm = Assert.IsType<NewNotebookViewModel>(shell.CurrentPage);
        Assert.Equal("ja", subtitleForm.SelectedSourceLanguage.Tag);
        Assert.True(subtitleForm.UsesCustomTargetLanguage);
        Assert.Equal("en-GB", subtitleForm.CustomTargetLanguage);
    }

    [Fact]
    public async Task BuildCommand_RequiresSourceAndReportsMissingFile()
    {
        var viewModel = new NewNotebookViewModel(
            () => throw new InvalidOperationException("A missing subtitle must be rejected before import."),
            _ => Task.CompletedTask);

        Assert.False(viewModel.BuildCommand.CanExecute(null));
        viewModel.SourcePath = Path.Combine(root, "source.srt");
        Assert.Equal("source", viewModel.Title);
        Assert.True(viewModel.BuildCommand.CanExecute(null));
        viewModel.Title = "";
        Assert.False(viewModel.BuildCommand.CanExecute(null));
        viewModel.Title = "Synthetic";

        await viewModel.BuildCommand.ExecuteAsync(null);

        Assert.Contains("找不到原文字幕", viewModel.StatusText);
        Assert.False(viewModel.IsBusy);
        Assert.True(viewModel.BuildCommand.CanExecute(null));
    }

    [Fact]
    public async Task CreateAsync_SavedKeyChanges_SelectsLatestProviderAndModel()
    {
        var store = new MemoryAiConfigurationStore();
        using var client = new HttpClient();
        var factory = new AiAnalyzerFactory(store, client);

        Assert.Null(await factory.CreateAsync());
        store.Value = new("gemini-synthetic", "synthetic-secret");
        var analyzer = Assert.IsType<GeminiAiSubtitleAnalyzer>(await factory.CreateAsync());
        Assert.Contains("gemini-synthetic", analyzer.CacheKey);
        store.Value = null;
        Assert.Null(await factory.CreateAsync());
        Assert.Equal(3, store.Reads);
    }

    [Fact]
    public async Task CreateAsync_UnreadableConfiguration_ThrowsInsteadOfFallingBack()
    {
        var store = new MemoryAiConfigurationStore { ReadFailure = new IOException("Synthetic settings failure") };
        using var client = new HttpClient();
        var factory = new AiAnalyzerFactory(store, client);

        await Assert.ThrowsAsync<IOException>(() => factory.CreateAsync());

        Assert.Equal(1, store.Reads);
    }

    [Fact]
    public async Task CreateHandlerAsync_RepeatedRuns_ReadsLatestSavedModelWithoutPermissionState()
    {
        var store = new MemoryAiConfigurationStore { Value = new("gemini-synthetic", "synthetic-secret") };
        var factory = new AutomaticRecordingFactory(store);
        var analysis = Selection(factory, store);

        await analysis.CreateHandlerAsync(CancellationToken.None);

        store.Value = new("gemini-other", "synthetic-secret");
        await analysis.CreateHandlerAsync(CancellationToken.None);
        Assert.Equal(2, factory.Calls);
        Assert.True(analysis.UsesProvider);
        Assert.Equal("gemini-other", analysis.Model);
        Assert.DoesNotContain("synthetic-secret", analysis.Header);
    }

    [Fact]
    public async Task BuildCommand_UnreadableConfiguration_LeavesImportedNotebookOnLibrary()
    {
        var settings = new MemoryAiConfigurationStore { ReadFailure = new IOException("Synthetic settings failure") };
        Directory.CreateDirectory(root);
        using var services = new AppServices(settings, new JsonLibraryStore(Path.Combine(root, "library.json")));
        var shell = new MainWindowViewModel(services);
        shell.NewNotebookCommand.Execute(null);
        var viewModel = Assert.IsType<NewNotebookViewModel>(shell.CurrentPage);
        viewModel.ImportSubtitles = true;
        viewModel.WorkDirectory = Path.Combine(root, "work");
        viewModel.SourcePath = Path.Combine(root, "source.srt");
        await File.WriteAllTextAsync(viewModel.SourcePath, "1\n00:00:00,000 --> 00:00:01,000\nSynthetic\n");

        await viewModel.BuildCommand.ExecuteAsync(null);

        var notebook = Assert.IsType<NotebookViewModel>(shell.CurrentPage);
        Assert.Contains("Synthetic settings failure", notebook.Analysis!.Message);
        Assert.Equal(viewModel.WorkDirectory, Assert.Single(shell.Notebooks).Directory);
        Assert.Equal(shell.SelectedNotebook, Assert.Single(await services.Library.ListAsync()));
        Assert.NotNull(await services.Notebooks.LoadAsync(viewModel.WorkDirectory));
        Assert.Empty((await services.WorkStore.LoadAsync(viewModel.WorkDirectory))!.Analyses);
    }

    [Fact]
    public async Task NoActiveProvider_ImportsSubtitlesAndSavesManualPinCard()
    {
        Directory.CreateDirectory(root);
        var settings = new MemoryAiConfigurationStore();
        using var services = new AppServices(settings, new JsonLibraryStore(Path.Combine(root, "library.json")),
            learning: new SqliteLearningStore(Path.Combine(root, "learning.db")));
        var shell = new MainWindowViewModel(services);
        shell.NewNotebookCommand.Execute(null);
        var creation = Assert.IsType<NewNotebookViewModel>(shell.CurrentPage);
        creation.ImportSubtitles = true;
        creation.WorkDirectory = Path.Combine(root, "work");
        creation.SourcePath = Path.Combine(root, "source.srt");
        await File.WriteAllTextAsync(creation.SourcePath, "1\n00:00:00,000 --> 00:00:01,000\nHello there\n");

        await creation.BuildCommand.ExecuteAsync(null);

        var notebook = Assert.IsType<NotebookViewModel>(shell.CurrentPage);
        Assert.Equal(NotebookViewModel.PinCardsTabIndex, notebook.SelectedTab);
        Assert.True(notebook.HasDialogues);
        Assert.False(notebook.HasAiSuggestions);
        Assert.True(notebook.ShowsAiGeneration);
        Assert.True(notebook.RebuildCommand.CanExecute(null));
        Assert.Null(Assert.Single(notebook.Snapshot.Dialogues).Analysis);
        var card = new PinCard(Guid.NewGuid(), "Hello there") { Meaning = "你好" };
        Assert.True(await notebook.SavePinCardAsync(card, verifySource: false));
        var saved = await services.Notebooks.LoadAsync(creation.WorkDirectory);
        Assert.Equal(card.Id, Assert.Single(saved!.PinCards).Id);
    }

    [Fact]
    public async Task BuildCommand_ConfiguredKey_UsesRemoteBatchSizeOnRepeatedRuns()
    {
        var store = new MemoryAiConfigurationStore { Value = new("gemini-synthetic", "synthetic-secret") };
        var factory = new AutomaticRecordingFactory(store);
        var analysis = Selection(factory, store);
        var viewModel = Creation(analysis);
        viewModel.TargetPath = null;
        Directory.CreateDirectory(root);
        var text = "1\n00:00:00,000 --> 00:00:01,000\nSynthetic\n";
        await File.WriteAllTextAsync(viewModel.SourcePath!, text);

        await viewModel.BuildCommand.ExecuteAsync(null);

        Assert.Null(viewModel.StatusText);
        Assert.Equal(1, factory.Calls);
        var state = (await new JsonWorkStore().LoadAsync(viewModel.WorkDirectory!))!;
        Assert.Equal(AnalysisRunViewModel.RemoteBatchSize, state.Request!.BatchSize);
        Assert.Null(state.Request.Target);
        await viewModel.BuildCommand.ExecuteAsync(null);
        Assert.Equal(2, factory.Calls);
        Assert.Null(viewModel.StatusText);
    }

    [Fact]
    public async Task BuildCommand_KeyAddedAndRemovedAfterFormLoad_RefreshesProviderAndBatchSize()
    {
        var store = new MemoryAiConfigurationStore();
        var factory = new AutomaticRecordingFactory(store);
        var analysis = Selection(factory, store);
        await analysis.LoadAsync();
        var creation = Creation(analysis);
        Directory.CreateDirectory(root);
        const string text = "1\n00:00:00,000 --> 00:00:01,000\nSynthetic\n";
        await File.WriteAllTextAsync(creation.SourcePath!, text);
        await File.WriteAllTextAsync(creation.TargetPath!, text);

        store.Value = new("gemini-synthetic", "synthetic-secret");
        await creation.BuildCommand.ExecuteAsync(null);

        Assert.True(analysis.UsesProvider);
        var state = (await new JsonWorkStore().LoadAsync(creation.WorkDirectory!))!;
        Assert.Equal(20, state.Request!.BatchSize);
        store.Value = null;
        await creation.BuildCommand.ExecuteAsync(null);
        Assert.False(analysis.UsesProvider);
        Assert.Contains("啟用 AI 供應商", analysis.Header);
        state = (await new JsonWorkStore().LoadAsync(creation.WorkDirectory!))!;
        Assert.Equal(20, state.Request!.BatchSize);
        Assert.Equal(1, factory.Calls);
        Assert.Null(creation.StatusText);
    }

    [Fact]
    public async Task AddModels_ValidatesEntireSelectionAndKeepsOneDefault()
    {
        var settings = new AiSettingsViewModel(new MemoryAiConfigurationStore());
        await settings.LoadAsync();
        var initialDefault = settings.Model;
        Assert.DoesNotContain(initialDefault, settings.AvailableModelSuggestions);

        Assert.NotNull(settings.AddModels(["gemini-new", "invalid"]));
        Assert.NotNull(settings.AddModels(["gemini-new", $" {initialDefault} "]));
        Assert.Equal(initialDefault, Assert.Single(settings.Models));

        Assert.Null(settings.AddModels([" gemini-new ", "gemini-other", "gemini-new"]));
        Assert.Equal(new[] { initialDefault, "gemini-new", "gemini-other" }, settings.Models);
        Assert.Equal(initialDefault, settings.Model);

        settings.RemoveModelCommand.Execute("gemini-other");
        Assert.Equal(initialDefault, settings.Model);
        settings.RemoveModelCommand.Execute(initialDefault);
        Assert.Equal("gemini-new", settings.Model);

        settings.Provider = AiProvider.Ollama;
        Assert.Empty(settings.AvailableModelSuggestions);
        Assert.Empty(settings.Models);
        Assert.Null(settings.AddModels(["local:latest", "local:small"]));
        Assert.Equal("local:latest", settings.Model);
    }

    [Fact]
    public async Task LoadAsync_SavedKey_DisplaysOnlyModelAndPresence()
    {
        var store = new MemoryAiConfigurationStore { Value = new("gemini-synthetic", "synthetic-secret") };
        var settings = new AiSettingsViewModel(store);

        await settings.LoadAsync();

        Assert.Equal("gemini-synthetic", settings.Model);
        Assert.True(settings.HasSavedKey);
        Assert.Empty(settings.ApiKey);
        Assert.Equal(0, store.Writes);
    }

    [Fact]
    public async Task SaveCommand_NewKey_ClearsInputAndDoesNotEchoSecret()
    {
        var store = new MemoryAiConfigurationStore();
        var settings = new AiSettingsViewModel(store) { ProfileName = "Synthetic", ApiKey = "synthetic-secret" };

        await settings.SaveCommand.ExecuteAsync(null);

        Assert.Equal("synthetic-secret", store.Value!.GetApiKey());
        Assert.Empty(settings.ApiKey);
        Assert.True(settings.HasSavedKey);
        Assert.DoesNotContain("synthetic-secret", settings.Message);
        settings.Model = "gemini-another";
        await settings.SaveCommand.ExecuteAsync(null);
        Assert.Equal("synthetic-secret", store.Value!.GetApiKey());
        Assert.Equal("gemini-another", store.Value.Model);
    }

    [Fact]
    public async Task ConfirmClearCommand_RequiresConfirmationThenRemovesSavedKey()
    {
        var store = new MemoryAiConfigurationStore { Value = new("gemini-synthetic", "synthetic-secret") };
        var settings = new AiSettingsViewModel(store);
        await settings.LoadAsync();
        await settings.ConfirmClearCommand.ExecuteAsync(null);
        Assert.NotNull(store.Value);

        settings.RequestClearCommand.Execute(null);
        await settings.ConfirmClearCommand.ExecuteAsync(null);

        Assert.Null(store.Value);
        Assert.False(settings.HasSavedKey);
        Assert.False(settings.IsClearConfirmationVisible);
    }

    [Fact]
    public async Task PrepareRun_UsesChosenModelWithoutActivatingOrWritingProfile()
    {
        Directory.CreateDirectory(root);
        var source = Path.Combine(root, "source.srt");
        await File.WriteAllTextAsync(source, "1\n00:00:00,000 --> 00:00:01,000\nHello there\n");
        var request = new BuildNotebookRequest(new(source, "en"), null, "Synthetic", Path.Combine(root, "work"));
        await Handler(null).PrepareAsync(request);
        var store = new MemoryAiConfigurationStore { Value = new("gemini-synthetic", "synthetic-secret") };
        var analysis = Selection(new AutomaticRecordingFactory(store), store);
        var profile = Assert.Single(await analysis.ListProfilesAsync(CancellationToken.None));
        var prepared = await analysis.PrepareRunAsync(profile, "gemini-other", request, CancellationToken.None);
        Assert.Equal(0, store.Writes);
        Assert.Equal("gemini-synthetic", store.Value.Model);
        Assert.Equal(1, prepared.Estimate.PendingBatches);
        Assert.True(prepared.Estimate.InputTokens > 0);
        var result = await prepared.Handler.HandleAsync(prepared.Request);
        Assert.Contains("gemini-other", result.Notebook.AnalysisProvider);
    }

    private AnalysisRunViewModel Selection(AutomaticRecordingFactory factory, MemoryAiConfigurationStore store) =>
        new(factory, store, Handler, "Synthetic subtitle pair");

    private NewNotebookViewModel Creation(AnalysisRunViewModel analysis) => new(
        () => Handler(null),
        async directory =>
        {
            var repository = new SqliteNotebookRepository();
            var saved = await repository.LoadAsync(directory);
            Assert.NotNull(saved);
            using var player = new NootBook.Infrastructure.Media.FfplayAudioPlayer("ffplay");
            var notebook = new NotebookViewModel(directory, saved, repository, new JsonWorkStore(),
                player, () => Handler(null), analysis);
            await analysis.LoadAsync();
            if (analysis.UsesProvider)
            {
                await notebook.RebuildCommand.ExecuteAsync(null);
                Assert.StartsWith("完成", notebook.Message);
            }
            else
            {
                Assert.True(notebook.RebuildCommand.CanExecute(null));
            }
        },
        analysis)
    {
        Title = "Synthetic",
        SourcePath = Path.Combine(root, "source.srt"),
        TargetPath = Path.Combine(root, "target.srt"),
        WorkDirectory = Path.Combine(root, "work"),
    };

    private static BuildNotebookHandler Handler(IAiSubtitleAnalyzer? analyzer) =>
        new(new SrtSubtitleParser(), analyzer, new JsonWorkStore(), new SqliteNotebookRepository(), new NeverProbe(), new NeverExtractor());

    public void Dispose()
    {
        if (Directory.Exists(root))
        {
            Directory.Delete(root, recursive: true);
        }
    }
}
