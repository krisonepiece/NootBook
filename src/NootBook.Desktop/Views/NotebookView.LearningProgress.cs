using Avalonia.Controls;
using Avalonia.Interactivity;
using NootBook.Desktop.Services;
using NootBook.Desktop.ViewModels;

namespace NootBook.Desktop.Views;

public partial class NotebookView
{
    private void OnOpenNotebookGroup(object? sender, RoutedEventArgs e)
    {
        if (DataContext is NotebookViewModel notebook &&
            TopLevel.GetTopLevel(this) is MainWindow { DataContext: MainWindowViewModel main })
            main.OpenNotebookGroup(notebook);
    }

    private async void OnToggleNotebookCompleted(object? sender, RoutedEventArgs e) =>
        await RunLearningActionAsync(NotebookMore, static (main, notebook) => main.ToggleNotebookCompletedAsync(notebook));

    private async void OnOpenNextGroupMember(object? sender, RoutedEventArgs e) =>
        await RunLearningActionAsync(sender as Button, static (main, notebook) => main.OpenNextGroupMemberAsync(notebook));

    private async void OnResumeNotebookStudy(object? sender, RoutedEventArgs e) =>
        await RunLearningActionAsync(sender as Button, static (main, notebook) => main.ResumeNotebookStudyAsync(notebook));

    /// <summary>Opens Practice with this notebook chosen as the card source.</summary>
    private async void OnPracticeNotebook(object? sender, RoutedEventArgs e) =>
        await RunLearningActionAsync(sender as Button, static async (main, notebook) =>
        {
            if (!await notebook.FlushEditsAsync())
                return;
            await main.PracticeCommand.ExecuteAsync(null);
            if (main.CurrentPage is StudyLibraryViewModel { IsPractice: true } practice &&
                practice.Sources.FirstOrDefault(source => source.Value == notebook.Directory) is { } source)
                practice.Source = source;
        });

    private async Task RunLearningActionAsync(Button? button, Func<MainWindowViewModel, NotebookViewModel, Task> action)
    {
        if (button is null || DataContext is not NotebookViewModel notebook ||
            TopLevel.GetTopLevel(this) is not MainWindow { DataContext: MainWindowViewModel main })
            return;

        button.SetCurrentValue(IsEnabledProperty, false);
        try { await action(main, notebook); }
        finally { button.SetCurrentValue(IsEnabledProperty, !notebook.IsBusy); }
    }

    /// <summary>
    /// Builds the header's ⋯ menu each time it opens, so labels and availability follow the notebook: AI suggestions,
    /// media/original audio, export, completion and notebook settings (design §7: low-frequency actions with a subtitle).
    /// </summary>
    private void OnNotebookMoreOpening(object? sender, EventArgs e)
    {
        if (sender is not MenuFlyout menu || DataContext is not NotebookViewModel notebook)
            return;
        menu.Items.Clear();
        if (notebook.ShowsAiGeneration)
        {
            var generate = MenuItems.Create(this, UiStrings.Get("UiGenerate"), UiStrings.Get("UiGenerateHelp"), "IconGenerate");
            generate.Command = notebook.RebuildCommand;
            menu.Items.Add(generate);
        }
        if (notebook.CanLinkLocalMedia)
        {
            var media = MenuItems.Create(this, UiStrings.Get("UiAddMedia"), UiStrings.Get("UiAttachMediaHelp"), "IconAudioFile");
            media.Click += OnAttachMedia;
            menu.Items.Add(media);
        }
        var export = MenuItems.Create(this, UiStrings.Get("UiExportPack"), UiStrings.Get("UiExportPackHelp"), "IconExport");
        export.Click += OnExportPackage;
        menu.Items.Add(export);
        menu.Items.Add(new Separator());
        if (!string.IsNullOrEmpty(notebook.CompletionActionLabel))
        {
            var completion = MenuItems.Create(this, notebook.CompletionActionLabel, iconKey: "IconConfirm");
            completion.Click += OnToggleNotebookCompleted;
            menu.Items.Add(completion);
        }
        var settings = MenuItems.Create(this, UiStrings.Get("UiEditNotebook"), iconKey: "IconSettings");
        settings.Click += OnEditNotebook;
        menu.Items.Add(settings);
    }
}
