using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using NootBook.Desktop.Services;
using NootBook.Desktop.ViewModels;
using NootBook.Desktop.Views;

namespace NootBook.Desktop;

/// <summary>Application root: composes services and opens the main window.</summary>
public partial class App : Avalonia.Application
{
    private AppServices? services;

    /// <inheritdoc />
    public override void Initialize()
    {
        AvaloniaXamlLoader.Load(this);
        DesktopPreferences.Load().Apply(this);
    }

    /// <inheritdoc />
    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            services = new AppServices();
            var viewModel = new MainWindowViewModel(services);
            desktop.MainWindow = new MainWindow { DataContext = viewModel };
            desktop.Exit += (_, _) => services.Dispose();
            _ = StartAsync(services, viewModel);
        }

        base.OnFrameworkInitializationCompleted();
    }

    private static async Task StartAsync(AppServices services, MainWindowViewModel viewModel)
    {
        try
        {
            await SampleNotebook.EnsureAsync(services);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            DesktopDiagnostics.Failure("Could not create the sample notebook.", exception);
        }
        await viewModel.LoadAsync();
        await viewModel.RefreshReviewDueAsync();
        await viewModel.CheckForUpdatesOnStartupAsync();
    }
}
