using System.Formats.Tar;
using System.IO.Compression;
using System.Runtime.InteropServices;

namespace NootBook.Infrastructure.Media;

/// <summary>Installs Piper and a private Python runtime into the application's local data.</summary>
public static class PiperRuntimeInstaller
{
    private const string PiperVersion = "1.8.0";
    private const string PythonRelease = "20261110";
    private const string PythonArchive = "cpython-3.12.16%2B20261110-x86_64-pc-windows-msvc-install_only_stripped.tar.gz";
    private const string PythonSha256 = "355ee61b8207b91574491b1c6dc9b0ebb4408fc56bfafe498f3ef439314b52dc";
    private const int PythonArchiveBytes = 22365213;
    private static readonly TimeSpan PackageInstallTimeout = TimeSpan.FromMinutes(20);

    // Chinese voices (phoneme_type "pinyin") need the [zh] extra and the g2pW model. Piper would fetch the model
    // unverified on the first sentence, so it is pinned here and installed up front.
    private const string ChineseModelUrl = "https://huggingface.co/datasets/rhasspy/piper-checkpoints/resolve/main/zh/zh_CN/_resources/g2pw.tar.gz?download=true";
    private const string ChineseModelSha256 = "252c6f561c11014fbb243d70aec993a816d82109887b91edcda0261ab9967060";
    private const int ChineseModelArchiveBytes = 112991734;
    private const long ChinesePackageBytes = 32 * 1000 * 1000;
    private const string ChineseReadyMarker = "zh-ready";
    private const string ChineseModelVerifiedMarker = ".verified";
    private static readonly TimeSpan ChineseWarmUpTimeout = TimeSpan.FromMinutes(5);

    // The [zh] closure verified end to end with Piper 1.8.0. Pinned because pip installs into the live runtime,
    // and a newer transformers or tokenizers release could otherwise change or break it on install day.
    private static readonly string[] ChinesePackages =
    [
        "PyYAML==6.0.5", "Pygments==2.21.0", "annotated-doc==0.0.7", "annotated-types==0.8.0", "anyio==4.16.0",
        "certifi==2026.11.20", "charset-normalizer==3.5.3", "click==8.5.1", "colorama==0.4.6", "filelock==4.6.1",
        "fsspec==2026.9.0", "g2pw==0.1.2", "h11==0.16.0", "hf-xet==1.8.2", "httpcore2==2.18.1", "httpx2==2.18.1",
        "huggingface_hub==2.7.0", "idna==3.22", "kernels==0.19.3", "markdown-it-py==4.4.0", "mdurl==0.1.2", "pydantic==2.14.4",
        "pydantic_core==2.50.5", "regex==2026.12.10", "requests==2.34.2", "rich==15.0.0", "safetensors==0.8.0",
        "sentence_stream==1.4.0", "shellingham==1.5.4", "tokenizers==0.23.3", "tomlkit==0.15.3", "tqdm==4.70.2",
        "transformers==5.27.1", "truststore==0.10.5", "typer==0.29.3", "typing-inspection==0.4.5", "typing_extensions==4.16.0",
        "unicode-rbnf==2.5.2", "urllib3==2.8.1"
    ];

    /// <summary>Approximate bytes downloaded by <see cref="InstallChineseAsync"/>, shown before asking.</summary>
    public const long ChineseDownloadBytes = ChineseModelArchiveBytes + ChinesePackageBytes;

    /// <summary>Whether this system can run the packaged Windows x64 engine.</summary>
    public static bool IsSupported => OperatingSystem.IsWindows() && RuntimeInformation.OSArchitecture == Architecture.X64;

    /// <summary>Checks whether the selected Python interpreter can load an existing Piper module.</summary>
    public static async Task<bool> HasPythonModuleAsync(string python, CancellationToken token = default)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(TimeSpan.FromSeconds(5));
        try
        {
            await MediaProcess.RunAsync(python, ["-m", "piper", "--help"], timeout.Token,
                new Dictionary<string, string?> { ["PYTHON_MANAGER_AUTOMATIC_INSTALL"] = "false", ["PYLAUNCHER_ALLOW_INSTALL"] = null });
            return true;
        }
        catch (Exception exception) when (!token.IsCancellationRequested &&
            exception is IOException or InvalidOperationException or OperationCanceledException)
        {
            return false;
        }
    }

    /// <summary>Returns the app-managed interpreter when Piper was installed.</summary>
    public static string? FindPython(string root)
    {
        var install = InstallDirectory(root);
        var python = Path.Combine(install, "python.exe");
        return File.Exists(python) && File.Exists(Path.Combine(install, "Lib", "site-packages", "piper", "__main__.py"))
            ? python : null;
    }

    /// <summary>Downloads, verifies and installs Piper into a per-user directory. Failed attempts discard staging files.</summary>
    public static async Task InstallAsync(string root, IProgress<RuntimeInstallProgress>? progress, CancellationToken token = default)
    {
        if (!IsSupported)
            throw new PlatformNotSupportedException("Automatic Piper installation requires Windows x64.");
        token.ThrowIfCancellationRequested();
        if (FindPython(root) is not null)
            return;

        using var staging = new RuntimeStaging(root);
        await ExtractPythonAsync(staging.Path, progress, token);
        var runtime = Path.Combine(staging.Path, "python");
        var python = Path.Combine(runtime, "python.exe");
        progress?.Report(new(RuntimeInstallStage.InstallingPackages));
        using (var pip = CancellationTokenSource.CreateLinkedTokenSource(token))
        {
            pip.CancelAfter(PackageInstallTimeout);
            try
            {
                await MediaProcess.RunAsync(python,
                    ["-I", "-m", "pip", "--isolated", "install", "--no-input", "--disable-pip-version-check", "--no-cache-dir",
                     "--only-binary=:all:", "--index-url=https://pypi.org/simple", $"piper-tts=={PiperVersion}"],
                    pip.Token, new Dictionary<string, string?> { ["PIP_CONFIG_FILE"] = "NUL" });
            }
            catch (OperationCanceledException exception) when (!token.IsCancellationRequested)
            {
                throw new TimeoutException("Installing the Piper packages timed out.", exception);
            }
        }
        progress?.Report(new(RuntimeInstallStage.Verifying));
        await MediaProcess.RunAsync(python, ["-I", "-m", "piper", "--help"], token);
        await RuntimeStaging.PromoteAsync(runtime, InstallDirectory(root), () => FindPython(root) is not null, token);
    }

    /// <summary>Whether the app-managed runtime can speak Chinese voices.</summary>
    public static bool HasChineseSupport(string root) =>
        FindPython(root) is not null && File.Exists(Path.Combine(InstallDirectory(root), ChineseReadyMarker));

    /// <summary>
    /// Adds Chinese support to an installed runtime: the [zh] packages, the verified g2pW model and the tokenizer
    /// files g2pW loads. The ready marker is written last, so an interrupted attempt is retried from the start.
    /// </summary>
    public static async Task InstallChineseAsync(string root, IProgress<RuntimeInstallProgress>? progress, CancellationToken token = default)
    {
        var python = FindPython(root) ?? throw new InvalidOperationException("Install Piper before adding Chinese support.");
        if (HasChineseSupport(root))
            return;
        var install = InstallDirectory(root);

        progress?.Report(new(RuntimeInstallStage.InstallingPackages));
        using (var pip = CancellationTokenSource.CreateLinkedTokenSource(token))
        {
            pip.CancelAfter(PackageInstallTimeout);
            try
            {
                await MediaProcess.RunAsync(python,
                    ["-I", "-m", "pip", "--isolated", "install", "--no-input", "--disable-pip-version-check", "--no-cache-dir",
                     "--only-binary=:all:", "--index-url=https://pypi.org/simple", $"piper-tts[zh]=={PiperVersion}", .. ChinesePackages],
                    pip.Token, new Dictionary<string, string?> { ["PIP_CONFIG_FILE"] = "NUL" });
            }
            catch (OperationCanceledException exception) when (!token.IsCancellationRequested)
            {
                throw new TimeoutException("Installing the Chinese packages timed out.", exception);
            }
        }

        // A verified model from an earlier attempt is kept, so a failed warm-up does not download 113 MB again.
        var verified = Path.Combine(ChineseModelDirectory(install), ChineseModelVerifiedMarker);
        var modelReady = File.Exists(verified) && (await File.ReadAllTextAsync(verified, token)).Trim() == ChineseModelSha256;
        if (!modelReady)
        {
            using var staging = new RuntimeStaging(root);
            var archive = Path.Combine(staging.Path, "g2pw.tar.gz");
            await MediaArchiveDownload.DownloadAsync(ChineseModelUrl, archive, ChineseModelArchiveBytes, ChineseModelSha256,
                RuntimeInstallProgress.Download(progress, ChineseModelArchiveBytes), token);
            progress?.Report(new(RuntimeInstallStage.Extracting));
            var extracted = Path.Combine(staging.Path, "g2pW");
            Directory.CreateDirectory(extracted);
            await using (var input = File.OpenRead(archive))
            await using (var decompressed = new GZipStream(input, CompressionMode.Decompress))
                await TarFile.ExtractToDirectoryAsync(decompressed, extracted, overwriteFiles: false, token);
            if (!File.Exists(Path.Combine(extracted, "g2pw.onnx")))
                throw new InvalidDataException("The Chinese pronunciation model is incomplete.");
            await File.WriteAllTextAsync(Path.Combine(extracted, ChineseModelVerifiedMarker), ChineseModelSha256, token);
            var target = ChineseModelDirectory(install);
            if (Directory.Exists(target))
                Directory.Delete(target, recursive: true);
            await RuntimeStaging.PromoteAsync(extracted, target, () => false, token);
        }

        // Loading the phonemizer once downloads the small bert-base-chinese tokenizer and proves the setup works.
        progress?.Report(new(RuntimeInstallStage.Verifying));
        using (var warmUp = CancellationTokenSource.CreateLinkedTokenSource(token))
        {
            warmUp.CancelAfter(ChineseWarmUpTimeout);
            try
            {
                await MediaProcess.RunAsync(python,
                    ["-I", "-X", "utf8", "-c",
                     "import sys; from piper.phonemize_chinese import ChinesePhonemizer; ChinesePhonemizer(sys.argv[1]).phonemize('你好')",
                     ChineseModelDirectory(install)],
                    warmUp.Token, HuggingFaceEnvironment(install, offline: false), install);
            }
            catch (OperationCanceledException exception) when (!token.IsCancellationRequested)
            {
                throw new TimeoutException("Preparing Chinese pronunciation timed out.", exception);
            }
        }
        await File.WriteAllTextAsync(Path.Combine(install, ChineseReadyMarker), PiperVersion, token);
    }

    /// <summary>Where g2pW lives: Piper's command line looks for it in "g2pW" under its working directory.</summary>
    internal static string ChineseModelDirectory(string install) => Path.Combine(install, "g2pW");

    /// <summary>The Hugging Face cache for the tokenizer, kept inside the runtime so removing it removes everything.</summary>
    internal static string HuggingFaceHome(string install) => Path.Combine(install, "hf-cache");

    /// <summary>
    /// Hugging Face settings for the managed runtime. Cache variables from the user's environment would take
    /// precedence over HF_HOME, so they are removed; synthesis runs offline from the cache the install filled.
    /// </summary>
    internal static Dictionary<string, string?> HuggingFaceEnvironment(string install, bool offline) => new()
    {
        ["HF_HOME"] = HuggingFaceHome(install),
        ["HF_HUB_CACHE"] = null,
        ["HUGGINGFACE_HUB_CACHE"] = null,
        ["HF_HUB_OFFLINE"] = offline ? "1" : null,
    };

    private static string InstallDirectory(string root) => Path.Combine(root, $"piper-{PiperVersion}");

    private static async Task ExtractPythonAsync(string staging, IProgress<RuntimeInstallProgress>? progress, CancellationToken token)
    {
        var url = $"https://github.com/astral-sh/python-build-standalone/releases/download/{PythonRelease}/{PythonArchive}";
        var path = Path.Combine(staging, "python.tar.gz");
        await MediaArchiveDownload.DownloadAsync(url, path, PythonArchiveBytes, PythonSha256,
            RuntimeInstallProgress.Download(progress, PythonArchiveBytes), token);
        progress?.Report(new(RuntimeInstallStage.Extracting));
        await using var archive = File.OpenRead(path);
        await using var decompressed = new GZipStream(archive, CompressionMode.Decompress);
        await TarFile.ExtractToDirectoryAsync(decompressed, staging, overwriteFiles: false, token);
    }
}
