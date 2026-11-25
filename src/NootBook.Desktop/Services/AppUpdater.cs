#if VELOPACK
using Velopack;
using Velopack.Sources;
#endif

namespace NootBook.Desktop.Services;

/// <summary>
/// Shared update state, so the startup check and the About settings panel see the same release.
/// </summary>
internal sealed class AppUpdater
{
    /// <summary>Delay after start-up before the automatic check, so it never competes with loading the library.</summary>
    internal static readonly TimeSpan StartupDelay = TimeSpan.FromSeconds(5);

    internal static AppUpdater Shared { get; } = new();

#if VELOPACK
    private readonly UpdateManager updates = new(new GithubSource(
        "https://github.com/krisonepiece/NootBook", accessToken: null, prerelease: false));
    private readonly object gate = new();
    private Task<UpdateInfo?>? checking;

    internal UpdateManager Manager => updates;

    /// <summary>The newest release found by the last check, until it is downloaded.</summary>
    internal UpdateInfo? Available { get; private set; }

    internal bool IsInstalled => updates.IsInstalled;

    /// <summary>Checks GitHub Releases; concurrent callers share one request.</summary>
    internal Task<UpdateInfo?> CheckAsync()
    {
        lock (gate)
            return checking ??= RunCheckAsync();
    }

    internal void ClearAvailable() => Available = null;

    private async Task<UpdateInfo?> RunCheckAsync()
    {
        // Leave the lock before the request, so the finally below never runs ahead of the assignment.
        await Task.Yield();
        try
        {
            Available = await updates.CheckForUpdatesAsync();
            return Available;
        }
        finally
        {
            lock (gate)
                checking = null;
        }
    }

    /// <summary>
    /// Runs the silent start-up check and returns the notice to show: a staged update waiting for a restart,
    /// or a newer release. Any failure stays silent; the user can still check from Settings.
    /// </summary>
    internal async Task<string?> CheckOnStartupAsync()
    {
        try
        {
            if (!updates.IsInstalled)
                return null;
            if (updates.UpdatePendingRestart is { } pending)
                return string.Format(UiStrings.Get("UiUpdateNoticeReady"), pending.Version);
            return await CheckAsync() is { } found
                ? string.Format(UiStrings.Get("UiUpdateNoticeAvailable"), found.TargetFullRelease.Version)
                : null;
        }
        catch (Exception exception)
        {
            DesktopDiagnostics.Failure("Could not check for updates on start-up.", exception);
            return null;
        }
    }
#else
    internal Task<string?> CheckOnStartupAsync() => Task.FromResult<string?>(null);
#endif
}
