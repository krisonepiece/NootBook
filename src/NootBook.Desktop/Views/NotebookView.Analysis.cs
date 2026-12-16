using Avalonia.Automation;
using Avalonia.Controls;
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
        var estimate = new TextBlock { TextWrapping = TextWrapping.Wrap, LineHeight = 22, Classes = { "tabular" } };
        AutomationProperties.SetLiveSetting(estimate, AutomationLiveSetting.Polite);
        var confirm = DialogShell.Primary(UiStrings.Get("UiAnalysisConfirmStart"));
        confirm.IsEnabled = false;
        var cancel = DialogShell.Cancel(UiStrings.Get("UiAnalysisConfirmCancel"));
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
        typeGroup.Children.Add(new TextBlock { Text = UiStrings.Get("UiAiTypes"), Classes = { "fieldLabel" } });
        typeGroup.Children.Add(kinds);
        var usageGroup = new StackPanel { Spacing = 8 };
        usageGroup.Children.Add(new TextBlock { Text = UiStrings.Get("UiAnalysisUsage"), Classes = { "fieldLabel" } });
        usageGroup.Children.Add(estimate);
        var help = new TextBlock { Text = UiStrings.Get("UiAnalysisEstimateHelp"), TextWrapping = TextWrapping.Wrap, Classes = { "caption" } };
        usageGroup.Children.Add(help);
        var content = new StackPanel { Spacing = 24 };
        content.Children.Add(choices);
        content.Children.Add(typeGroup);
        content.Children.Add(usageGroup);
        var dialog = DialogShell.Create(UiStrings.Get("UiAnalysisConfirmTitle"), content, [cancel, confirm]);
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
