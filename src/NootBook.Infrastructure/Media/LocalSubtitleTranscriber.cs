using System.ComponentModel;
using System.IO.Compression;
using System.Runtime.InteropServices;
using NootBook.Application.Common;
using NootBook.Domain.Subtitles;
using NootBook.Infrastructure.Subtitles;

namespace NootBook.Infrastructure.Media;

/// <summary>Installs a verified Whisper runtime and multilingual model, then transcribes media on the local CPU.</summary>
public sealed class LocalSubtitleTranscriber
{
    private const string RuntimeVersion = "v1.8.3";
    private const string RuntimeUrl = $"https://github.com/ggml-org/whisper.cpp/releases/download/{RuntimeVersion}/whisper-bin-x64.zip";
    private const string RuntimeSha256 = "d824b1e37599f882b396e73f1ee0bfd5d0529f700314c48311dcbd00b803321d";
    private const int RuntimeBytes = 3968674;
    private const string ModelFile = "ggml-base.bin";
    private const string ModelRevision = "5359861c739e955e79d9a303bcbc70fb988958b1";
    private const string ModelUrl = $"https://huggingface.co/ggerganov/whisper.cpp/resolve/{ModelRevision}/{ModelFile}";
    private const string ModelSha256 = "60ed5bc3dd14eea856493d334349b405782ddcaf0028d4b5df4088345fba2efe";
    private const int ModelBytes = 147951465;
    private const int MissingWindowsDll = unchecked((int)0xC0000135);
    private const int WindowsModuleNotFound = 126;
    private static readonly string[] RuntimeFiles = ["whisper-cli.exe", "whisper.dll", "ggml.dll", "ggml-base.dll", "ggml-cpu.dll"];
    // Language codes in the pinned multilingual base model. Cantonese was added in large-v3.
    private static readonly HashSet<string> ModelLanguages = new(
        ("en zh de es ru ko fr ja pt tr pl ca nl ar sv it id hi fi vi he uk el ms cs ro da hu ta no th ur hr bg lt " +
         "la mi ml cy sk te fa lv bn sr az sl kn et mk br eu is hy ne mn bs kk sq sw gl mr pa si km sn yo so af oc ka " +
         "be tg sd gu am yi lo uz fo ht ps tk nn mt sa lb my bo tl mg as tt haw ln ha ba jw su").Split(' '),
        StringComparer.Ordinal);
    private static readonly SemaphoreSlim InstallLock = new(1);
    private readonly string root;
    private readonly string runtime;
    private readonly string model;

    /// <summary>Uses the application's per-user media runtime storage.</summary>
    public LocalSubtitleTranscriber() : this(LocalApplicationStorage.GetPath("WhisperRuntime")) { }

    internal LocalSubtitleTranscriber(string root)
    {
        this.root = Path.GetFullPath(root);
        runtime = Path.Combine(this.root, $"whisper-{RuntimeVersion}");
        model = Path.Combine(this.root, ModelFile);
    }

    /// <summary>Whether automatic installation is available for this platform.</summary>
    public static bool IsSupported => OperatingSystem.IsWindows() && RuntimeInformation.OSArchitecture == Architecture.X64;

    /// <summary>Whether the local runtime and model are available.</summary>
    public bool IsModelReady => HasRuntime && HasModel;

    private bool HasRuntime => RuntimeFiles.All(file => File.Exists(Path.Combine(runtime, file)));

    private bool HasModel => new FileInfo(model) is { Exists: true, Length: ModelBytes };

    /// <summary>Downloads the runtime and model when missing. Reports progress as a fraction from zero to one.</summary>
    public async Task EnsureModelAsync(IProgress<double>? progress, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!IsSupported)
            throw new PlatformNotSupportedException("Automatic Whisper installation requires Windows x64.");
        await InstallLock.WaitAsync(cancellationToken);
        try
        {
            if (IsModelReady)
            {
                progress?.Report(1);
                return;
            }

            using var staging = new RuntimeStaging(root);
            var needsRuntime = !HasRuntime;
            var needsModel = !HasModel;
            var total = (needsRuntime ? RuntimeBytes : 0) + (needsModel ? ModelBytes : 0);
            var downloaded = 0L;
            var lastPercentage = 0;
            var bytes = new InlineProgress<long>(received =>
            {
                var percentage = Math.Min(99, (int)((downloaded + received) * 100 / total));
                if (percentage <= lastPercentage)
                    return;
                lastPercentage = percentage;
                progress?.Report(percentage / 100d);
            });

            progress?.Report(0);
            if (needsRuntime)
            {
                await InstallRuntimeAsync(staging.Path, bytes, cancellationToken);
                downloaded = RuntimeBytes;
            }
            if (needsModel)
            {
                var stagedModel = Path.Combine(staging.Path, ModelFile);
                await MediaArchiveDownload.DownloadAsync(ModelUrl, stagedModel, ModelBytes, ModelSha256, bytes, cancellationToken);
                cancellationToken.ThrowIfCancellationRequested();
                try
                {
                    File.Move(stagedModel, model, overwrite: true);
                }
                catch (IOException) when (HasModel)
                {
                    // Another process installed the verified model and may already be using it.
                }
            }
            progress?.Report(1);
        }
        finally
        {
            InstallLock.Release();
        }
    }

    /// <summary>Generates timestamped subtitles offline. Whisper detects the language when no supported tag is supplied.</summary>
    public async Task<IReadOnlyList<SubtitleCue>> TranscribeAsync(string videoPath, string? language,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        ArgumentException.ThrowIfNullOrWhiteSpace(videoPath);
        if (!IsModelReady)
            throw new InvalidOperationException("Download the local subtitle model before transcribing.");

        var job = Path.Combine(root, ".transcribe-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(job);
        try
        {
            const string audio = "audio.wav";
            const string output = "subtitles";
            await MediaProcess.RunAsync(MediaToolLocator.Resolve("ffmpeg"),
                ["-nostdin", "-hide_banner", "-loglevel", "error", "-i", Path.GetFullPath(videoPath), "-map", "0:a:0",
                 "-af", "aresample=async=1:first_pts=0", "-ar", "16000", "-ac", "1", "-c:a", "pcm_s16le", Path.Combine(job, audio)],
                cancellationToken);
            // Relative paths keep Whisper's arguments ASCII even with a localized Windows profile path.
            await RunWhisperAsync(runtime,
                ["-m", Path.GetRelativePath(job, model), "-f", audio, "-l", ResolveLanguage(language), "-ng", "-np", "-osrt", "-of", output],
                cancellationToken, job);
            var outputPath = Path.Combine(job, output + ".srt");
            var content = File.Exists(outputPath) ? await File.ReadAllTextAsync(outputPath, cancellationToken) : "";
            cancellationToken.ThrowIfCancellationRequested();
            return ParseOutput(content);
        }
        finally
        {
            Directory.Delete(job, recursive: true);
        }
    }

    internal static string ResolveLanguage(string? language)
    {
        var primary = language?.Trim().Split('-', 2)[0].ToLowerInvariant();
        return primary switch
        {
            "cmn" => "zh",
            "fil" => "tl",
            "jv" => "jw",
            { } code when ModelLanguages.Contains(code) => code,
            _ => "auto",
        };
    }

    internal static IReadOnlyList<SubtitleCue> ParseOutput(string content)
    {
        if (string.IsNullOrWhiteSpace(content.TrimStart('\uFEFF')))
            throw new InvalidDataException("No subtitles were produced.");

        var cues = new SrtSubtitleParser().Parse(content)
            .Where(cue => !cue.Text.Equals("[BLANK_AUDIO]", StringComparison.OrdinalIgnoreCase))
            .ToArray();
        return cues.Length > 0 ? cues : throw new InvalidDataException("No subtitles were produced.");
    }

    private async Task InstallRuntimeAsync(string staging, IProgress<long> bytes, CancellationToken token)
    {
        var archive = Path.Combine(staging, "whisper.zip");
        await MediaArchiveDownload.DownloadAsync(RuntimeUrl, archive, RuntimeBytes, RuntimeSha256, bytes, token);
        await ZipFile.ExtractToDirectoryAsync(archive, staging, overwriteFiles: false, token);
        var release = Path.Combine(staging, "Release");
        await RunWhisperAsync(release, ["-h"], token, release);

        Directory.CreateDirectory(runtime);
        foreach (var file in RuntimeFiles)
        {
            token.ThrowIfCancellationRequested();
            var installed = Path.Combine(runtime, file);
            try
            {
                File.Move(Path.Combine(release, file), installed);
            }
            catch (IOException) when (File.Exists(installed))
            {
                // A complete atomic file move from the same pinned runtime is already present.
            }
        }
    }

    /// <summary>A separate type so the app can explain this known cause in its own language.</summary>
    internal sealed class MissingVisualCppException(Exception inner)
        : InvalidOperationException("Whisper requires the Microsoft Visual C++ Redistributable (x64).", inner);

    private static async Task RunWhisperAsync(string directory, string[] arguments, CancellationToken token, string workingDirectory)
    {
        try
        {
            await MediaProcess.RunAsync(Path.Combine(directory, RuntimeFiles[0]), arguments, token, workingDirectory: workingDirectory);
        }
        catch (Exception exception) when (exception is MediaProcess.ExitException { ExitCode: MissingWindowsDll } or
            FileNotFoundException { InnerException: Win32Exception { NativeErrorCode: WindowsModuleNotFound } })
        {
            throw new MissingVisualCppException(exception);
        }
    }
}
