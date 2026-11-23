using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using NootBook.Application.Notebooks.BuildNotebook;
using NootBook.Desktop.Services;
using NootBook.Desktop.ViewModels;

namespace NootBook.Desktop.Views;

public partial class NotebookView
{
    private NotebookViewModel? confirmationOwner;

    private void BindAnalysisConfirmation()
    {
        if (confirmationOwner is not null) confirmationOwner.ConfirmAnalysis = null;
        confirmationOwner = DataContext as NotebookViewModel;
        if (confirmationOwner is { } notebook)
            notebook.ConfirmAnalysis = (request, token) => ConfirmAnalysisAsync(notebook, request, token);
    }

    private async Task<ConfirmedAnalysis?> ConfirmAnalysisAsync(NotebookViewModel notebook, BuildNotebookRequest request,
        CancellationToken cancellationToken)
    {
        if (TopLevel.GetTopLevel(this) is not Window owner || notebook.Analysis is not { } analysis)
            return null;
        var profiles = await analysis.ListProfilesAsync(cancellationToken);
        var choices = new AiModelPicker(profiles);
        var estimate = new TextBlock { TextWrapping = TextWrapping.Wrap, FontSize = 14, LineHeight = 26 };
        var confirm = new Button { Content = UiStrings.Get("UiAnalysisConfirmStart"), IsEnabled = false, IsDefault = true, Classes = { "accent" } };
        var cancel = new Button { Content = UiStrings.Get("UiAnalysisConfirmCancel"), IsCancel = true };
        var initialKinds = request.CardKinds?.Split(',');
        CheckBox Kind(string key, string kind) => new() { Content = UiStrings.Get(key), IsChecked = initialKinds is null || initialKinds.Contains(kind) };
        var words = Kind("UiWord", "word");
        var phrases = Kind("UiPhrase", "phrase");
        var sentences = Kind("UiSentence", "sentence");
        var kinds = new WrapPanel { ItemSpacing = 20, LineSpacing = 8 };
        kinds.Children.Add(words);
        kinds.Children.Add(phrases);
        kinds.Children.Add(sentences);
        var typeGroup = new StackPanel { Spacing = 8 };
        typeGroup.Children.Add(new TextBlock { Text = UiStrings.Get("UiAiTypes"), FontWeight = FontWeight.SemiBold });
        typeGroup.Children.Add(kinds);
        var usageGroup = new StackPanel { Spacing = 8 };
        usageGroup.Children.Add(new TextBlock { Text = UiStrings.Get("UiAnalysisUsage"), FontWeight = FontWeight.SemiBold });
        usageGroup.Children.Add(estimate);
        var help = new TextBlock { Text = UiStrings.Get("UiAnalysisEstimateHelp"), TextWrapping = TextWrapping.Wrap,
            FontSize = 13, LineHeight = 21 };
        help.Bind(TextBlock.ForegroundProperty, new Avalonia.Markup.Xaml.MarkupExtensions.DynamicResourceExtension("SecondaryTextBrush"));
        usageGroup.Children.Add(help);
        var content = new StackPanel { Spacing = 24 };
        content.Children.Add(choices);
        content.Children.Add(typeGroup);
        content.Children.Add(usageGroup);
        var actions = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 12,
            HorizontalAlignment = HorizontalAlignment.Right, Margin = new Avalonia.Thickness(0, 24, 0, 0) };
        actions.Children.Add(confirm);
        actions.Children.Add(cancel);
        var panel = new DockPanel { Margin = new Avalonia.Thickness(24) };
        DockPanel.SetDock(actions, Dock.Bottom);
        panel.Children.Add(actions);
        panel.Children.Add(new ScrollViewer { Content = content, HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled });
        var dialog = new Window { Title = UiStrings.Get("UiAnalysisConfirmTitle"), Width = 520, MinWidth = 440, MinHeight = 320,
            MaxHeight = 640, SizeToContent = SizeToContent.Height,
            WindowStartupLocation = WindowStartupLocation.CenterOwner, Content = panel };
        ConfirmedAnalysis? pending = null;
        var version = 0;
        using var lifetime = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        async Task UpdateAsync()
        {
            var current = ++version;
            pending = null;
            confirm.IsEnabled = false;
            if (choices.Profile is not { } profile || choices.Model is not { } selectedModel) return;
            var selectedKinds = string.Join(",", new[] { words.IsChecked == true ? "word" : null, phrases.IsChecked == true ? "phrase" : null,
                sentences.IsChecked == true ? "sentence" : null }.OfType<string>());
            if (selectedKinds.Length == 0)
            {
                estimate.Text = UiStrings.Get("UiAnalysisSelectType");
                return;
            }
            var selectedRequest = request with { CardKinds = selectedKinds == "word,phrase,sentence" ? null : selectedKinds };
            estimate.Text = UiStrings.Get("UiAnalysisEstimating");
            try
            {
                var prepared = await Task.Run(() => analysis.PrepareRunAsync(profile, selectedModel, selectedRequest, lifetime.Token), lifetime.Token);
                if (current != version || lifetime.IsCancellationRequested) return;
                var plan = prepared.Estimate;
                estimate.Text = string.Format(UiStrings.Get("UiAnalysisEstimate"), plan.DialogueCount, plan.TotalBatches,
                    plan.CachedBatches, plan.PendingBatches, plan.InputTokens);
                pending = prepared;
                confirm.IsEnabled = true;
            }
            catch (OperationCanceledException) { }
            catch (Exception exception)
            {
                if (current == version && !lifetime.IsCancellationRequested)
                    estimate.Text = string.Format(UiStrings.Get("UiAnalysisError"), UiStrings.ErrorDetail(exception));
            }
        }
        choices.SelectionChanged += async (_, _) => await UpdateAsync();
        words.IsCheckedChanged += async (_, _) => await UpdateAsync();
        phrases.IsCheckedChanged += async (_, _) => await UpdateAsync();
        sentences.IsCheckedChanged += async (_, _) => await UpdateAsync();
        confirm.Click += (_, _) => { if (pending is not null) dialog.Close(pending); };
        cancel.Click += (_, _) => dialog.Close();
        dialog.Closed += (_, _) => lifetime.Cancel();
        using var registration = cancellationToken.Register(() => Dispatcher.UIThread.Post(() => dialog.Close()));
        if (profiles.Count == 0) estimate.Text = UiStrings.Get("UiAnalysisNoProfiles");
        else _ = UpdateAsync();
        cancellationToken.ThrowIfCancellationRequested();
        return await dialog.ShowDialog<ConfirmedAnalysis?>(owner);
    }

}
