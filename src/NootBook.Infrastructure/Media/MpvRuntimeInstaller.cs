using System.IO.Compression;
using System.Runtime.InteropServices;

namespace NootBook.Infrastructure.Media;

/// <summary>Installs an mpv release into an app-owned directory.</summary>
/// <param name="root">Application runtime storage under the current user's local data.</param>
public sealed class MpvRuntimeInstaller(string root)
{
    private const string Version = "v0.42.0";

    private string InstallDirectory => Path.Combine(root, $"mpv-{Version}");

    /// <summary>Whether there is a native Windows package for the current system.</summary>
    public static bool IsSupported => OperatingSystem.IsWindows() && RuntimeInformation.OSArchitecture is Architecture.X64 or Architecture.Arm64;

    /// <summary>Returns the path to the app-managed mpv executable, if present.</summary>
    public string? FindExecutable()
    {
        var path = Path.Combine(InstallDirectory, "mpv.exe");
        return File.Exists(path) ? path : null;
    }

    /// <summary>Downloads, verifies and tests mpv before making it available to the application.</summary>
    public async Task InstallAsync(IProgress<RuntimeInstallProgress>? progress, CancellationToken token = default)
    {
        if (!IsSupported)
            throw new PlatformNotSupportedException("Automatic mpv installation requires Windows x64 or ARM64.");
        token.ThrowIfCancellationRequested();
        if (FindExecutable() is not null)
            return;

        var (platform, length, sha256) = RuntimeInformation.OSArchitecture == Architecture.Arm64
            ? ("aarch64", 47413664L, "6ea73a506a9c4372b253494c84b1a58d7b2cd09bcd290e4521cddee1f74401c6")
            : ("x86_64", 65699428L, "c7d4ff6a67dd33659f71d81efa56335fea2213c7522fd67235f3abf0d9ea1dbd");
        var url = $"https://github.com/mpv-player/mpv/releases/download/{Version}/mpv-{Version}-{platform}-w64-mingw32-full.zip";
        using var staging = new RuntimeStaging(root);
        var files = Path.Combine(staging.Path, "mpv");
        Directory.CreateDirectory(files);
        var zip = Path.Combine(staging.Path, "mpv.zip");
        await MediaArchiveDownload.DownloadAsync(url, zip, length, sha256, RuntimeInstallProgress.Download(progress, length), token);
        progress?.Report(new(RuntimeInstallStage.Extracting));
        await ZipFile.ExtractToDirectoryAsync(zip, files, overwriteFiles: false, token);
        progress?.Report(new(RuntimeInstallStage.Verifying));
        var result = await MediaProcess.RunAsync(Path.Combine(files, "mpv.com"), ["--no-config", "--version"], token);
        if (!File.Exists(Path.Combine(files, "mpv.exe")) || !result.StartsWith($"mpv {Version}", StringComparison.Ordinal))
            throw new InvalidDataException("The installed mpv version could not be verified.");

        await RuntimeStaging.PromoteAsync(files, InstallDirectory, () => FindExecutable() is not null, token);
    }
}
