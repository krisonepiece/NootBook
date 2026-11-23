using NootBook.Application.Analysis;
using NootBook.Application.Library;
using NootBook.Application.Media;
using NootBook.Application.Notebooks.BuildNotebook;
using NootBook.Application.Persistence;
using NootBook.Infrastructure.Analysis;
using NootBook.Infrastructure.Media;
using NootBook.Infrastructure.Persistence;
using NootBook.Infrastructure.Subtitles;
using NootBook.Package.Sqlite;

namespace NootBook.Desktop.Services;

/// <summary>Composition root of the desktop app. Uses the same use cases as the CLI; nothing is reimplemented.</summary>
public sealed class AppServices : IDisposable
{
    /// <summary>Private learner state stored outside teaching content.</summary>
    public SqliteLearningStore Learning { get; }

    /// <summary>Local Piper integration configured by the user.</summary>
    public ITtsService Speech { get; } = new LocalSpeechSettings();

    private readonly FfplayAudioPlayer audioPlayer = new();
    private readonly HttpClient httpClient = new(new HttpClientHandler { AllowAutoRedirect = false })
    {
        Timeout = Timeout.InfiniteTimeSpan,
    };

    /// <summary>Creates the desktop's shared adapters; no network request is made.</summary>
    /// <param name="aiSettings">Optional configuration adapter; defaults to Windows encrypted storage.</param>
    /// <param name="library">Optional library store; defaults to the user's local library.</param>
    /// <param name="learning">Optional private learning store.</param>
    public AppServices(IAiConfigurationStore? aiSettings = null, ILibraryStore? library = null,
        SqliteLearningStore? learning = null)
    {
        AiSettings = aiSettings ?? new WindowsAiConfigurationStore();
        Analyzers = new AiAnalyzerFactory(AiSettings, httpClient);
        Library = library ?? new JsonLibraryStore();
        Learning = learning ?? new SqliteLearningStore();
    }

    /// <summary>Machine-local encrypted Gemini settings.</summary>
    public IAiConfigurationStore AiSettings { get; }

    /// <summary>Selects the provider from the latest saved settings.</summary>
    public IAiAnalyzerFactory Analyzers { get; }

    /// <summary>The user's Library.</summary>
    public ILibraryStore Library { get; }

    /// <summary>Committed notebooks (<c>notebook.db</c>).</summary>
    public INotebookRepository Notebooks { get; } = new SqliteNotebookRepository();

    /// <summary>Checkpoints and intermediate files.</summary>
    public IWorkStore WorkStore { get; } = new SqliteWorkStore();

    /// <summary>Clip preview.</summary>
    public IAudioPlayer AudioPlayer => audioPlayer;

    /// <summary>Creates the local build use case for subtitles and audio.</summary>
    public BuildNotebookHandler CreateBuildHandler() => CreateBuildHandler(null);

    /// <summary>Creates the common build use case with the analyzer selected for this invocation.</summary>
    /// <param name="analyzer">Analyzer selected from the current configuration, if requested.</param>
    /// <returns>The shared Application handler.</returns>
    public BuildNotebookHandler CreateBuildHandler(IAiSubtitleAnalyzer? analyzer)
    {
        var probe = new FfprobeMediaProbe(MediaToolLocator.Resolve("ffprobe"));
        return new BuildNotebookHandler(
            new SrtSubtitleParser(),
            analyzer,
            WorkStore,
            Notebooks,
            probe,
            new FfmpegAudioClipExtractor(MediaToolLocator.Resolve("ffmpeg"), probe));
    }

    /// <inheritdoc />
    public void Dispose()
    {
        audioPlayer.Dispose();
        httpClient.Dispose();
    }
}
