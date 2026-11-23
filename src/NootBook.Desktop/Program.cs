using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using NootBook.Desktop.Services;

namespace NootBook.Desktop;

/// <summary>Desktop entry point.</summary>
internal static class Program
{
    private static Action? applyUpdateAfterExit;

    internal static bool RestartForUpdate(IClassicDesktopStyleApplicationLifetime desktop, Action applyUpdate)
    {
        var closing = false;
        applyUpdateAfterExit = applyUpdate;
        try
        {
            closing = desktop.TryShutdown();
            return closing;
        }
        finally
        {
            if (!closing)
                applyUpdateAfterExit = null;
        }
    }

    /// <summary>Starts the Avalonia desktop lifetime. No Avalonia API may be used before this runs.</summary>
    [STAThread]
    public static void Main(string[] args)
    {
#if VELOPACK
        Velopack.VelopackApp.Build().SetAutoApplyOnStartup(false).Run();
#endif
        BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
        try
        {
            applyUpdateAfterExit?.Invoke();
        }
        catch (Exception exception)
        {
            DesktopDiagnostics.Failure("Could not start the NootBook updater.", exception);
        }
    }

    /// <summary>Avalonia configuration; also used by the XAML previewer.</summary>
    public static AppBuilder BuildAvaloniaApp() =>
        AppBuilder.Configure<App>()
            .UsePlatformDetect()
            .WithInterFont()
            .LogToTrace();
}
