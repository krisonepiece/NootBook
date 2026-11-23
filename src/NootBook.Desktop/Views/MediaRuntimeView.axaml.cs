using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using NootBook.Desktop.Services;
using NootBook.Infrastructure.Media;

namespace NootBook.Desktop.Views;

/// <summary>A media tool managed by the settings and installation dialog.</summary>
public enum MediaRuntimeKind
{
    /// <summary>Video playback.</summary>
    Mpv,
    /// <summary>Offline speech.</summary>
    Piper,
    /// <summary>Audio extraction and playback.</summary>
    Ffmpeg
}

/// <summary>Shows the installation status and action for one media runtime.</summary>
public partial class MediaRuntimeView : UserControl
{
    private const double Megabyte = 1024 * 1024;
    private readonly LocalSpeechSettings speech = new();
    private readonly MpvRuntimeInstaller mpv;
    private CancellationTokenSource? lifetime;
    private CancellationTokenSource? install;
    private Window? extractionDialog;

    /// <summary>Creates the runtime status control.</summary>
    public MediaRuntimeView() : this(MpvVideoPlayer.Runtime) { }

    private MediaRuntimeView(MpvRuntimeInstaller mpv)
    {
        this.mpv = mpv;
        InitializeComponent();
    }

    /// <summary>The media tool displayed by this card.</summary>
    public MediaRuntimeKind Kind { get; set; }

    internal static async Task<bool> EnsureAudioExtractionAsync(Window owner)
    {
        if (CanExtractAudio())
            return true;

        var dialog = new Window { Title = UiStrings.Get("UiFfmpegToolTitle"), Width = 480, SizeToContent = SizeToContent.Height,
            WindowStartupLocation = WindowStartupLocation.CenterOwner };
        var view = new MediaRuntimeView { Kind = MediaRuntimeKind.Ffmpeg, extractionDialog = dialog };
        var cancel = new Button { Content = UiStrings.Get("UiCancel"), IsCancel = true };
        cancel.Click += (_, _) => dialog.Close(false);
        dialog.Content = new StackPanel
        {
            Margin = new Thickness(20), Spacing = 12, Children = { view, cancel }
        };
        return await dialog.ShowDialog<bool>(owner);
    }

    private static bool HasTool(string name) => MediaExecutable.Find(MediaToolLocator.Resolve(name)) is not null;

    private static bool CanExtractAudio() => HasTool("ffmpeg") && HasTool("ffprobe");

    private bool CanInstall => Kind switch
    {
        MediaRuntimeKind.Piper => PiperRuntimeInstaller.IsSupported,
        MediaRuntimeKind.Ffmpeg => FfmpegRuntimeInstaller.IsSupported,
        _ => MpvRuntimeInstaller.IsSupported
    };

    internal static Task ShowVideoSettingsAsync(Window owner, MpvRuntimeInstaller mpv)
    {
        var view = new MediaRuntimeView(mpv) { Margin = new Thickness(20) };
        var dialog = new Window { Title = UiStrings.Get("UiVideoStudySettings"), Width = 540, Height = 255,
            WindowStartupLocation = WindowStartupLocation.CenterOwner };
        var close = new Button { Content = UiStrings.Get("UiClose"), Margin = new Thickness(20, 0, 20, 16) };
        close.Click += (_, _) => dialog.Close();
        DockPanel.SetDock(close, Dock.Bottom);
        dialog.Content = new DockPanel { Children = { close, view } };
        return dialog.ShowDialog(owner);
    }

    /// <inheritdoc />
    protected override async void OnLoaded(RoutedEventArgs e)
    {
        base.OnLoaded(e);
        lifetime = new CancellationTokenSource();
        ToolTitle.Text = UiStrings.Get(Kind switch
        {
            MediaRuntimeKind.Piper => "UiPiperToolTitle",
            MediaRuntimeKind.Ffmpeg => "UiFfmpegToolTitle",
            _ => "UiMpvToolTitle"
        });
        Install.Content = UiStrings.Get(Kind switch
        {
            MediaRuntimeKind.Piper => "UiInstallPiper",
            MediaRuntimeKind.Ffmpeg => "UiFfmpegInstall",
            _ => "UiVideoInstallMpv"
        });
        await RefreshAsync();
    }

    internal async Task RefreshAsync()
    {
        if (lifetime is null || Progress.IsVisible)
            return;
        var token = lifetime.Token;
        Status.Text = UiStrings.Get("UiMediaToolChecking");
        Install.IsVisible = false;
        try
        {
            var available = Kind switch
            {
                MediaRuntimeKind.Piper => await Task.Run(() => speech.HasPiperAsync(token), token),
                MediaRuntimeKind.Ffmpeg => CanExtractAudio() && (extractionDialog is not null || HasTool("ffplay")),
                _ => MpvVideoPlayer.FindExecutable(mpv.FindExecutable()) is not null
            };
            if (!token.IsCancellationRequested)
            {
                SetStatus(available, CanInstall);
                if (available)
                    extractionDialog?.Close(true);
            }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (Exception exception)
        {
            DesktopDiagnostics.Failure(UiStrings.Get("UiMediaToolCheckFailed"), exception);
            if (!token.IsCancellationRequested)
                Status.Text = UiStrings.Get("UiMediaToolCheckFailed");
        }
    }

    /// <inheritdoc />
    protected override void OnUnloaded(RoutedEventArgs e)
    {
        lifetime?.Cancel();
        lifetime?.Dispose();
        lifetime = null;
        Progress.IsVisible = false;
        base.OnUnloaded(e);
    }

    private async void OnInstall(object? sender, RoutedEventArgs e)
    {
        if (lifetime is null || Progress.IsVisible)
            return;
        using var install = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
        this.install = install;
        var token = install.Token;
        Status.Text = UiStrings.Get(Kind switch
        {
            MediaRuntimeKind.Piper => "UiPiperInstalling",
            MediaRuntimeKind.Ffmpeg => "UiFfmpegInstalling",
            _ => "UiVideoInstallingMpv"
        });
        Install.IsVisible = false;
        CancelInstall.Content = UiStrings.Get("UiInstallCancel");
        CancelInstall.IsVisible = true;
        Progress.IsIndeterminate = true;
        Progress.IsVisible = true;
        var progress = new Progress<RuntimeInstallProgress>(ShowProgress);
        Func<IProgress<RuntimeInstallProgress>, CancellationToken, Task> run = Kind switch
        {
            MediaRuntimeKind.Piper => LocalSpeechSettings.InstallPiperAsync,
            MediaRuntimeKind.Ffmpeg => FfmpegRuntimeInstaller.InstallAsync,
            _ => mpv.InstallAsync
        };
        try
        {
            await Task.Run(() => run(progress, token), token);
            if (!token.IsCancellationRequested)
            {
                if (Kind == MediaRuntimeKind.Ffmpeg &&
                    (!CanExtractAudio() || (extractionDialog is null && !HasTool("ffplay"))))
                    throw new InvalidOperationException("FFmpeg is installed but could not be located. Check the NOOTBOOK media tool paths.");
                SetStatus(available: true, supported: true);
                extractionDialog?.Close(true);
            }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            if (lifetime?.IsCancellationRequested == false)
            {
                Status.Text = UiStrings.Get("UiInstallCancelled");
                Install.IsVisible = true;
            }
        }
        catch (Exception exception)
        {
            var failure = UiStrings.Get(Kind switch
            {
                MediaRuntimeKind.Piper => "UiPiperInstallFailed",
                MediaRuntimeKind.Ffmpeg => "UiFfmpegInstallFailed",
                _ => "UiVideoMpvInstallFailed"
            });
            DesktopDiagnostics.Failure(failure, exception);
            Status.Text = $"{failure} {FailureReason(exception)}";
            Install.IsVisible = true;
        }
        finally
        {
            this.install = null;
            CancelInstall.IsVisible = false;
            Progress.IsVisible = false;
        }
    }

    private void OnCancelInstall(object? sender, RoutedEventArgs e) => install?.Cancel();

    private void ShowProgress(RuntimeInstallProgress progress)
    {
        if (install is null)
            return;
        Progress.IsIndeterminate = progress.Fraction is null;
        Progress.Value = progress.Fraction ?? 0;
        Status.Text = progress.Stage switch
        {
            RuntimeInstallStage.Downloading => string.Format(CultureInfo.CurrentCulture, UiStrings.Get("UiInstallDownloading"),
                progress.Bytes / Megabyte, progress.TotalBytes / Megabyte, (progress.Fraction ?? 0) * 100),
            RuntimeInstallStage.Extracting => UiStrings.Get("UiInstallExtracting"),
            RuntimeInstallStage.InstallingPackages => UiStrings.Get("UiInstallPackages"),
            _ => UiStrings.Get("UiInstallVerifying")
        };
    }

    private static string FailureReason(Exception exception) => exception switch
    {
        TimeoutException => UiStrings.Get("UiInstallReasonStalled"),
        HttpRequestException => UiStrings.Get("UiInstallReasonNetwork"),
        InvalidDataException => UiStrings.Get("UiInstallReasonVerification"),
        UnauthorizedAccessException or IOException => UiStrings.Get("UiInstallReasonFileAccess"),
        _ => string.Format(CultureInfo.CurrentCulture, UiStrings.Get("UiInstallReasonOther"), UiStrings.ErrorDetail(exception))
    };

    private void SetStatus(bool available, bool supported)
    {
        Status.Text = UiStrings.Get(available ? "UiMediaToolInstalled" :
            !supported ? "UiMediaToolManual" :
            extractionDialog is not null ? "UiFfmpegNeededForExtraction" : "UiMediaToolMissing");
        Install.IsVisible = !available && supported;
    }
}
