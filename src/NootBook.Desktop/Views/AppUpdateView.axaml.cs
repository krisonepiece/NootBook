using System.Reflection;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Interactivity;
using NootBook.Desktop.Services;
#if VELOPACK
using Avalonia.Controls.ApplicationLifetimes;
using NootBook.Desktop.ViewModels;
using Velopack;
#endif

namespace NootBook.Desktop.Views;

/// <summary>Displays the app version and manages app updates.</summary>
public partial class AppUpdateView : UserControl
{
#if VELOPACK
    private static AppUpdater Updater => AppUpdater.Shared;
    private UpdateInfo? available;
    private VelopackAsset? ready;
#endif

    private bool loadingPreference;

    /// <summary>Creates the About settings panel.</summary>
    public AppUpdateView()
    {
        InitializeComponent();
        loadingPreference = true;
        CheckOnStartup.IsChecked = DesktopPreferences.Load().CheckUpdatesOnStartup;
        loadingPreference = false;
    }

    private async void OnCheckOnStartupChanged(object? sender, RoutedEventArgs e)
    {
        if (loadingPreference)
            return;
        var enabled = CheckOnStartup.IsChecked == true;
        try
        {
            await DesktopPreferences.UpdateAsync(saved => saved with { CheckUpdatesOnStartup = enabled });
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            DesktopDiagnostics.Failure("Could not save the update preference.", exception);
        }
    }

    /// <inheritdoc />
    protected override void OnLoaded(RoutedEventArgs e)
    {
        base.OnLoaded(e);
        var assembly = typeof(Program).Assembly;
        var version = assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion.Split('+')[0]
            ?? assembly.GetName().Version?.ToString() ?? "—";
#if VELOPACK
        version = Updater.Manager.CurrentVersion?.ToString() ?? version;
#endif
        VersionRow.Title = $"NootBook {version}";
        AutomationProperties.SetName(VersionRow, string.Format(UiStrings.Get("UiUpdateCurrentVersion"), version));

#if VELOPACK
        if (Updater.Manager.IsInstalled)
        {
            CheckUpdate.IsEnabled = !UpdateProgress.IsVisible;
            try
            {
                if (!UpdateProgress.IsVisible && Updater.Manager.UpdatePendingRestart is { } pending)
                    ShowReady(pending);
                else if (!UpdateProgress.IsVisible && ready is null && Updater.Available is { } found)
                    ShowAvailable(found);
            }
            catch (Exception exception)
            {
                ShowError("UiUpdateCheckFailed", exception);
            }
            return;
        }
#endif
        ShowStatus(UiStrings.Get("UiUpdateUnavailable"));
    }

    private void ShowStatus(string? text, bool error = false)
    {
        VersionRow.Description = text;
        VersionRow.IsError = error;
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
            if (Updater.Manager.UpdatePendingRestart is { } pending)
            {
                ShowReady(pending);
                return;
            }

            ready = null;
            RestartUpdate.IsVisible = false;
            if (await Updater.CheckAsync() is { } candidate)
                ShowAvailable(candidate);
            else
                ShowStatus(UiStrings.Get("UiUpdateCurrent"));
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
            await Updater.Manager.DownloadUpdatesAsync(candidate, progress.Report);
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
            ShowStatus(UiStrings.Get("UiUpdateRestartBusy"), error: true);
            return;
        }

        try
        {
            if (!Program.RestartForUpdate(desktop, () => Updater.Manager.ApplyUpdatesAndRestart(target)))
                ShowStatus(UiStrings.Get("UiUpdateRestartBusy"), error: true);
        }
        catch (Exception exception)
        {
            ShowError("UiUpdateRestartFailed", exception);
        }
    }

    private void ShowAvailable(UpdateInfo candidate)
    {
        available = candidate;
        DownloadUpdate.IsVisible = true;
        ShowStatus(string.Format(UiStrings.Get("UiUpdateAvailable"), candidate.TargetFullRelease.Version));
    }

    private void ShowReady(VelopackAsset target)
    {
        available = null;
        Updater.ClearAvailable();
        ready = target;
        DownloadUpdate.IsVisible = false;
        RestartUpdate.IsVisible = true;
        ShowStatus(string.Format(UiStrings.Get("UiUpdateReady"), target.Version));
    }

    private void SetProgress(string status, bool indeterminate)
    {
        ShowStatus(UiStrings.Get(status));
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
        ShowStatus(UiStrings.Get(status), error: true);
        DesktopDiagnostics.Failure(UiStrings.Get(status), exception);
    }
#else
    private void OnCheckUpdate(object? sender, RoutedEventArgs e) { }
    private void OnDownloadUpdate(object? sender, RoutedEventArgs e) { }
    private void OnRestartUpdate(object? sender, RoutedEventArgs e) { }
#endif
}
