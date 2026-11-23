using NootBook.Application.Common;

namespace NootBook.Infrastructure.Media;

/// <summary>
/// Finds FFmpeg tools: <c>NOOTBOOK_FFMPEG</c>/<c>NOOTBOOK_FFPROBE</c>/<c>NOOTBOOK_FFPLAY</c> environment variable,
/// then the managed download, <c>tools/ffmpeg/</c> next to the application, and finally PATH.
/// An explicit path from the command line always takes precedence and is handled by the caller.
/// </summary>
public static class MediaToolLocator
{
    /// <summary>Resolves <paramref name="tool"/> (<c>ffmpeg</c>, <c>ffprobe</c> or <c>ffplay</c>).</summary>
    public static string Resolve(string tool)
    {
        if (LocalApplicationStorage.GetSetting(tool.ToUpperInvariant()) is { Length: > 0 } fromEnvironment)
        {
            return fromEnvironment;
        }

        var bundled = Path.Combine(AppContext.BaseDirectory, "tools", "ffmpeg", OperatingSystem.IsWindows() ? $"{tool}.exe" : tool);
        return FfmpegRuntimeInstaller.FindExecutable(tool) ?? (File.Exists(bundled) ? bundled : tool);
    }
}
