using System.Reflection;
using Avalonia.Controls;
using Avalonia.Interactivity;
using NootBook.Desktop.Services;
#if VELOPACK
using Avalonia.Controls.ApplicationLifetimes;
using NootBook.Desktop.ViewModels;
using Velopack;
using Velopack.Sources;
#endif

namespace NootBook.Desktop.Views;

/// <summary>Displays the app version and manages user-initiated updates.</summary>
public partial class AppUpdateView : UserControl
{
#if VELOPACK
    private readonly UpdateManager updates = new(new GithubSource(
        "https://github.com/krisonepiece/NootBook", accessToken: null, prerelease: false));
    private UpdateInfo? available;
    private VelopackAsset? ready;
#endif

    /// <summary>Creates the About settings panel.</summary>
    public AppUpdateView() => InitializeComponent();

    /// <inheritdoc />
    protected override void OnLoaded(RoutedEventArgs e)
    {
        base.OnLoaded(e);
        var assembly = typeof(Program).Assembly;
        var version = assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion.Split('+')[0]
            ?? assembly.GetName().Version?.ToString() ?? "—";
#if VELOPACK
        version = updates.CurrentVersion?.ToString() ?? version;
#endif
        VersionText.Text = string.Format(UiStrings.Get("UiUpdateCurrentVersion"), version);

#if VELOPACK
        if (updates.IsInstalled)
        {
            CheckUpdate.IsEnabled = !UpdateProgress.IsVisible;
            try
            {
                if (!UpdateProgress.IsVisible && updates.UpdatePendingRestart is { } pending)
                    ShowReady(pending);
            }
            catch (Exception exception)
            {
                ShowError("UiUpdateCheckFailed", exception);
            }
            return;
        }
#endif
        Status.Text = UiStrings.Get("UiUpdateUnavailable");
    }

#if VELOPACK
    private async void OnCheckUpdate(object? sender, RoutedEventArgs e)
    {
        if (UpdateProgress.IsVisible)
            return;

        available = null;
        DownloadUpdate.IsVisible = false;
        SetProgress("UiUpdateChecking", indeterminate: true);
        try
        {
            // A staged update can still be installed if the device is now offline.
            if (updates.UpdatePendingRestart is { } pending)
            {
                ShowReady(pending);
                return;
            }

            ready = null;
            RestartUpdate.IsVisible = false;
            available = await updates.CheckForUpdatesAsync();
            Status.Text = available is { } candidate
                ? string.Format(UiStrings.Get("UiUpdateAvailable"), candidate.TargetFullRelease.Version)
                : UiStrings.Get("UiUpdateCurrent");
            DownloadUpdate.IsVisible = available is not null;
        }
        catch (Exception exception)
        {
            ShowError("UiUpdateCheckFailed", exception);
        }
        finally
        {
            EndProgress();
        }
    }

    private async void OnDownloadUpdate(object? sender, RoutedEventArgs e)
    {
        if (available is not { } candidate || UpdateProgress.IsVisible)
            return;

        SetProgress("UiUpdateDownloading", indeterminate: false);
        try
        {
            IProgress<int> progress = new Progress<int>(value => UpdateProgress.Value = value);
            await updates.DownloadUpdatesAsync(candidate, progress.Report);
            ShowReady(candidate.TargetFullRelease);
        }
        catch (Exception exception)
        {
            ShowError("UiUpdateDownloadFailed", exception);
        }
        finally
        {
            EndProgress();
        }
    }

    private void OnRestartUpdate(object? sender, RoutedEventArgs e)
    {
        if (ready is not { } target ||
            Avalonia.Application.Current?.ApplicationLifetime is not IClassicDesktopStyleApplicationLifetime desktop)
            return;

        if (desktop.Windows.Count > 1 ||
            desktop.MainWindow?.DataContext is MainWindowViewModel { HasActiveNotebookJobs: true })
        {
            Status.Text = UiStrings.Get("UiUpdateRestartBusy");
            return;
        }

        try
        {
            if (!Program.RestartForUpdate(desktop, () => updates.ApplyUpdatesAndRestart(target)))
                Status.Text = UiStrings.Get("UiUpdateRestartBusy");
        }
        catch (Exception exception)
        {
            ShowError("UiUpdateRestartFailed", exception);
        }
    }

    private void ShowReady(VelopackAsset target)
    {
        available = null;
        ready = target;
        DownloadUpdate.IsVisible = false;
        RestartUpdate.IsVisible = true;
        Status.Text = string.Format(UiStrings.Get("UiUpdateReady"), target.Version);
    }

    private void SetProgress(string status, bool indeterminate)
    {
        Status.Text = UiStrings.Get(status);
        UpdateProgress.IsIndeterminate = indeterminate;
        UpdateProgress.Value = 0;
        UpdateProgress.IsVisible = true;
        CheckUpdate.IsEnabled = DownloadUpdate.IsEnabled = RestartUpdate.IsEnabled = false;
    }

    private void EndProgress()
    {
        UpdateProgress.IsVisible = false;
        CheckUpdate.IsEnabled = DownloadUpdate.IsEnabled = RestartUpdate.IsEnabled = true;
    }

    private void ShowError(string status, Exception exception)
    {
        Status.Text = UiStrings.Get(status);
        DesktopDiagnostics.Failure(Status.Text, exception);
    }
#else
    private void OnCheckUpdate(object? sender, RoutedEventArgs e) { }
    private void OnDownloadUpdate(object? sender, RoutedEventArgs e) { }
    private void OnRestartUpdate(object? sender, RoutedEventArgs e) { }
#endif
}
