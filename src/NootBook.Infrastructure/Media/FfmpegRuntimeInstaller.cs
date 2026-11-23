using System.IO.Compression;
using System.Runtime.InteropServices;
using NootBook.Application.Common;

namespace NootBook.Infrastructure.Media;

/// <summary>Installs the Windows FFmpeg tools in the user's NootBook data directory.</summary>
public static class FfmpegRuntimeInstaller
{
    private const string Version = "9.0.2";
    private const string ArchiveName = $"ffmpeg-{Version}-essentials_build";
    // Gyan's official GitHub mirror serves the same archive as gyan.dev, which is too slow for a reliable install.
    private const string DownloadUrl = $"https://github.com/GyanD/codexffmpeg/releases/download/{Version}/{ArchiveName}.zip";
    private const string Sha256 = "60f467265b1e312373dbcd92200c2618a74850f98d3d078e94296bb3fa2047ba";
    private const long ArchiveBytes = 114768076;
    private static readonly string[] Tools = ["ffmpeg", "ffprobe", "ffplay"];
    private static readonly string Root = LocalApplicationStorage.GetPath("FfmpegRuntime");
    private static readonly string InstallDirectory = Path.Combine(Root, ArchiveName);

    /// <summary>Whether the managed download supports the current platform.</summary>
    public static bool IsSupported => OperatingSystem.IsWindows() && RuntimeInformation.OSArchitecture == Architecture.X64;

    internal static string? FindExecutable(string tool)
    {
        if (!IsSupported)
            return null;
        var path = Path.Combine(InstallDirectory, "bin", $"{tool}.exe");
        return File.Exists(path) ? path : null;
    }

    private static bool IsInstalled() => Tools.All(tool => FindExecutable(tool) is not null);

    /// <summary>Downloads, verifies and installs FFmpeg, ffprobe and ffplay for the current user.</summary>
    public static async Task InstallAsync(IProgress<RuntimeInstallProgress>? progress, CancellationToken token = default)
    {
        if (!IsSupported)
            throw new PlatformNotSupportedException("Automatic FFmpeg installation requires Windows x64.");

        token.ThrowIfCancellationRequested();
        if (IsInstalled())
            return;

        using var staging = new RuntimeStaging(Root);
        var archive = Path.Combine(staging.Path, "ffmpeg.zip");
        await MediaArchiveDownload.DownloadAsync(DownloadUrl, archive, ArchiveBytes, Sha256,
            RuntimeInstallProgress.Download(progress, ArchiveBytes), token);
        progress?.Report(new(RuntimeInstallStage.Extracting));
        await ZipFile.ExtractToDirectoryAsync(archive, staging.Path, overwriteFiles: false, token);
        progress?.Report(new(RuntimeInstallStage.Verifying));
        var files = Path.Combine(staging.Path, ArchiveName);
        foreach (var tool in Tools)
        {
            var version = await MediaProcess.RunAsync(Path.Combine(files, "bin", $"{tool}.exe"), ["-version"], token);
            if (!version.StartsWith($"{tool} version {Version}", StringComparison.Ordinal))
                throw new InvalidDataException($"The installed {tool} version could not be verified.");
        }

        await RuntimeStaging.PromoteAsync(files, InstallDirectory, IsInstalled, token);
    }
}
