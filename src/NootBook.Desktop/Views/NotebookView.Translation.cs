using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Templates;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using NootBook.Application.Analysis;
using NootBook.Desktop.Services;
using NootBook.Desktop.ViewModels;
using NootBook.Domain.Dialogues;

namespace NootBook.Desktop.Views;

public partial class NotebookView
{
    private bool translationDialogOpen;

    private async void OnOpenTranslationRepair(object? sender, RoutedEventArgs e) => await OpenTranslationRepairAsync();

    private async Task OpenTranslationRepairAsync(bool useSelection = true)
    {
        if (translationDialogOpen || DataContext is not NotebookViewModel { IsBusy: false, Analysis: { } analysis } notebook ||
            TopLevel.GetTopLevel(this) is not Window owner)
            return;

        translationDialogOpen = true;
        try
        {
            var selectedLines = (useSelection ? DialogueList.SelectedItems : null)?.OfType<DialogueItemViewModel>()
                .Where(item => SubtitleTranslationRepair.CanRepair(item.Dialogue, allowSupplement: true))
                .Select(item => item.Dialogue.Id).ToHashSet() ?? [];
            var profiles = await analysis.ListProfilesAsync(CancellationToken.None);
            if (ReferenceEquals(DataContext, notebook))
                await ShowTranslationRepairAsync(owner, notebook, profiles, selectedLines);
        }
        catch (Exception exception)
        {
            notebook.Message = string.Format(UiStrings.Get("UiSubtitleRepairFailed"), UiStrings.ErrorDetail(exception));
        }
        finally
        {
            translationDialogOpen = false;
        }
    }

    private static async Task ShowTranslationRepairAsync(Window owner, NotebookViewModel notebook, IReadOnlyList<AiProfile> profiles,
        IReadOnlySet<Guid> selectedLines)
    {
        var available = notebook.Snapshot.Dialogues;
        var totalPending = available.Count(line => SubtitleTranslationRepair.CanRepair(line, allowSupplement: true));
        var choices = new AiModelPicker(profiles);
        var mode = new ComboBox { HorizontalAlignment = HorizontalAlignment.Stretch };
        mode.SetValue(AutomationProperties.NameProperty, UiStrings.Get("UiSubtitleRepairMode"));
        mode.Items.Add(UiStrings.Get("UiSubtitleRepairDirectMode"));
        mode.Items.Add(UiStrings.Get("UiSubtitleRepairRealignMode"));
        mode.SelectedIndex = 0;
        var scope = new ComboBox { HorizontalAlignment = HorizontalAlignment.Stretch };
        scope.SetValue(AutomationProperties.NameProperty, UiStrings.Get("UiSubtitleRepairScope"));
        scope.Items.Add(UiStrings.Get("UiSubtitleRepairAllPending"));
        if (selectedLines.Count > 0 && selectedLines.Count < totalPending)
            scope.Items.Add(string.Format(UiStrings.Get("UiSubtitleRepairSelectedPending"), selectedLines.Count));
        scope.SelectedIndex = 0;
        var supplement = new CheckBox
        {
            Content = UiStrings.Get("UiSubtitleRepairSupplement"),
            IsChecked = totalPending > 0 && !available.Any(line => line.RequiresReview),
        };
        var preview = new Button { Content = UiStrings.Get("UiSubtitleRepairPreview"), IsDefault = true, Classes = { "accent" } };
        var apply = new Button { Content = UiStrings.Get("UiSubtitleRepairApply"), IsVisible = false, Classes = { "accent" } };
        var close = new Button { Content = UiStrings.Get("UiSubtitleRepairCancel"), IsCancel = true };
        var status = new TextBlock { TextWrapping = TextWrapping.Wrap };
        status.SetValue(AutomationProperties.LiveSettingProperty, AutomationLiveSetting.Polite);
        var results = new ListBox
        {
            IsVisible = false,
            MaxHeight = 360,
            ItemTemplate = new FuncDataTemplate<string>((text, _) => new TextBlock
            {
                Text = text, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4),
            }),
        };
        ScrollViewer.SetHorizontalScrollBarVisibility(results, ScrollBarVisibility.Disabled);
        var settings = new StackPanel { Spacing = 8, Margin = new Thickness(0, 0, 0, 12) };
        settings.Children.Add(choices);
        settings.Children.Add(mode);
        if (scope.Items.Count > 1)
            settings.Children.Add(scope);
        settings.Children.Add(supplement);
        settings.Children.Add(status);
        var actions = new StackPanel
        {
            Orientation = Orientation.Horizontal, Spacing = 12, HorizontalAlignment = HorizontalAlignment.Right,
            Margin = new Thickness(0, 12, 0, 0),
        };
        actions.Children.Add(preview);
        actions.Children.Add(apply);
        actions.Children.Add(close);
        var panel = new DockPanel { Margin = new Thickness(24) };
        DockPanel.SetDock(settings, Dock.Top);
        DockPanel.SetDock(actions, Dock.Bottom);
        panel.Children.Add(settings);
        panel.Children.Add(actions);
        panel.Children.Add(results);
        var dialog = new Window
        {
            Title = UiStrings.Get("UiSubtitleRepair"), Width = 650, MinWidth = 440, MinHeight = 235, MaxHeight = 640,
            SizeToContent = SizeToContent.Height,
            WindowStartupLocation = WindowStartupLocation.CenterOwner, Content = panel,
        };

        using var lifetime = new CancellationTokenSource();
        TranslationRepairDraft? draft = null;
        var pending = totalPending;
        var running = false;
        var saving = false;

        bool IsDirectTranslation() => mode.SelectedIndex == 0;

        void ResetPreview()
        {
            draft = null;
            results.ItemsSource = null;
            results.IsVisible = false;
            apply.IsVisible = false;
            preview.IsVisible = true;
            supplement.IsVisible = !IsDirectTranslation();
            var allowSupplement = IsDirectTranslation() || supplement.IsChecked == true;
            pending = available.Count(line => SubtitleTranslationRepair.CanRepair(line, allowSupplement) &&
                (scope.SelectedIndex != 1 || selectedLines.Contains(line.Id)));
            preview.IsEnabled = !running && choices.Model is not null && pending > 0;
            status.Text = profiles.Count == 0 ? UiStrings.Get("UiAnalysisNoProfiles")
                : pending == 0 ? UiStrings.Get("UiSubtitleRepairNothingPending") : null;
        }

        choices.SelectionChanged += (_, _) => ResetPreview();
        mode.SelectionChanged += (_, _) => ResetPreview();
        scope.SelectionChanged += (_, _) => ResetPreview();
        supplement.IsCheckedChanged += (_, _) => ResetPreview();
        preview.Click += async (_, _) =>
        {
            if (running || choices.Profile is not { } profile || choices.Model is not { } model)
                return;
            ResetPreview();
            var directTranslation = IsDirectTranslation();
            var progressKey = directTranslation ? "UiSubtitleRepairDirectProgress" : "UiSubtitleRepairProgress";
            running = true;
            choices.IsEnabled = mode.IsEnabled = scope.IsEnabled = supplement.IsEnabled = preview.IsEnabled = false;
            status.Text = string.Format(UiStrings.Get(progressKey), 0, pending);
            try
            {
                var progress = new Progress<int>(count =>
                {
                    if (running && !lifetime.IsCancellationRequested)
                        status.Text = string.Format(UiStrings.Get(progressKey), count, pending);
                });
                draft = await notebook.PreviewTranslationRepairAsync(profile, model,
                    directTranslation || supplement.IsChecked == true, scope.SelectedIndex == 1 ? selectedLines : null,
                    progress, lifetime.Token, directTranslation: directTranslation);
                if (lifetime.IsCancellationRequested)
                    return;
                var changes = draft.Preview.Changes;
                var supplemented = changes.Count(change => change.After.AlignmentStatus == AlignmentStatus.AiSupplemented);
                var rows = changes.Select(change =>
                {
                    var key = (directTranslation, change.After.AlignmentStatus) switch
                    {
                        (true, _) => "UiSubtitleRepairDirectLine",
                        (false, AlignmentStatus.AiSupplemented) => "UiSubtitleRepairSupplementedLine",
                        _ => "UiSubtitleRepairPreviewLine",
                    };
                    return string.Format(UiStrings.Get(key), change.Line, change.Before.OriginalText, change.After.Translation);
                }).Concat(draft.Preview.Suggestions.Select(suggestion => string.Format(UiStrings.Get("UiSubtitleRepairUncertainLine"),
                    suggestion.Line, notebook.Snapshot.Dialogues[suggestion.Line - 1].OriginalText, suggestion.Translation))).ToArray();
                results.ItemsSource = rows;
                results.IsVisible = rows.Length > 0;
                apply.IsVisible = changes.Count > 0;
                preview.IsVisible = !apply.IsVisible;
                var remaining = draft.Preview.Requested - changes.Count;
                status.Text = directTranslation
                    ? string.Format(UiStrings.Get("UiSubtitleRepairDirectSummary"), changes.Count, remaining)
                    : string.Format(UiStrings.Get("UiSubtitleRepairSummary"), changes.Count - supplemented, supplemented, remaining);
            }
            catch (OperationCanceledException) when (lifetime.IsCancellationRequested) { }
            catch (Exception exception)
            {
                if (!lifetime.IsCancellationRequested)
                    status.Text = string.Format(UiStrings.Get("UiSubtitleRepairFailed"), UiStrings.ErrorDetail(exception));
            }
            finally
            {
                running = false;
                if (!lifetime.IsCancellationRequested)
                    choices.IsEnabled = mode.IsEnabled = scope.IsEnabled = supplement.IsEnabled = preview.IsEnabled = true;
            }
        };
        apply.Click += async (_, _) =>
        {
            if (saving || draft is null)
                return;
            saving = true;
            choices.IsEnabled = mode.IsEnabled = scope.IsEnabled = supplement.IsEnabled = apply.IsEnabled = close.IsEnabled = false;
            var applied = false;
            try
            {
                applied = await notebook.ApplyTranslationRepairAsync(draft);
                if (!applied)
                    status.Text = notebook.Message;
            }
            catch (Exception exception)
            {
                status.Text = UiStrings.ErrorDetail(exception);
            }
            finally
            {
                saving = false;
                choices.IsEnabled = mode.IsEnabled = scope.IsEnabled = supplement.IsEnabled = apply.IsEnabled = close.IsEnabled = true;
            }
            if (applied)
                dialog.Close();
        };
        close.Click += (_, _) => dialog.Close();
        dialog.Closing += (_, args) => args.Cancel = saving;
        dialog.Closed += (_, _) => lifetime.Cancel();
        ResetPreview();
        await dialog.ShowDialog(owner);
    }
}
