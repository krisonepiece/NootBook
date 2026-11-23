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
