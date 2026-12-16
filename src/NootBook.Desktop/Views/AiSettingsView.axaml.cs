using System.ComponentModel;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Media;
using NootBook.Desktop.Services;
using NootBook.Desktop.ViewModels;

namespace NootBook.Desktop.Views;

/// <summary>Local AI provider settings.</summary>
public partial class AiSettingsView : UserControl
{
    private AiSettingsViewModel? settings;

    /// <summary>Creates the view.</summary>
    public AiSettingsView() => InitializeComponent();

    /// <inheritdoc />
    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        if (settings is not null)
            settings.PropertyChanged -= OnSettingsChanged;
        settings = DataContext as AiSettingsViewModel;
        if (settings is not null)
            settings.PropertyChanged += OnSettingsChanged;
    }

    // 移除設定 asks in a danger dialog; the view model's two-step removal stays the source of truth.
    private async void OnSettingsChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(AiSettingsViewModel.IsClearConfirmationVisible) || sender is not AiSettingsViewModel
            { IsClearConfirmationVisible: true } model || TopLevel.GetTopLevel(this) is not Window owner)
            return;
        var confirmed = await DialogShell.ConfirmAsync(owner, UiStrings.Get("UiAiRemoveTitle"), UiStrings.Get("UiAiRemoveHelp"),
            UiStrings.Get("UiAiConfirmRemove"), danger: true, focusCancel: true);
        if (confirmed)
            await model.ConfirmClearCommand.ExecuteAsync(null);
        else
            model.CancelClearCommand.Execute(null);
    }

    private async void OnAddModels(object? sender, RoutedEventArgs e)
    {
        if (DataContext is not AiSettingsViewModel settings || TopLevel.GetTopLevel(this) is not Window owner)
            return;

        var suggestions = settings.AvailableModelSuggestions
            .Select(model => new CheckBox { Content = model }).ToArray();
        var customLabel = UiStrings.Get("UiAiCustomModel");
        var custom = new TextBox { PlaceholderText = UiStrings.Get("UiAiModelId"), MaxLength = 200 };
        AutomationProperties.SetName(custom, customLabel);
        var error = new TextBlock { TextWrapping = TextWrapping.Wrap, IsVisible = false };
        error.Bind(TextBlock.ForegroundProperty, error.GetResourceObservable("DangerBrush"));
        AutomationProperties.SetLiveSetting(error, AutomationLiveSetting.Polite);
        var confirm = DialogShell.Primary(UiStrings.Get("UiAiConfirmModels"));
        confirm.IsEnabled = false;
        var cancel = DialogShell.Cancel();
        var content = new StackPanel { Spacing = 16 };
        if (suggestions.Length > 0)
        {
            var choices = new StackPanel { Spacing = 4 };
            choices.Children.Add(new TextBlock { Text = UiStrings.Get("UiAiSuggestedModels"), Classes = { "fieldLabel" } });
            foreach (var suggestion in suggestions)
                choices.Children.Add(suggestion);
            content.Children.Add(choices);
        }
        content.Children.Add(new StackPanel
        {
            Spacing = 6,
            Children = { new TextBlock { Text = customLabel, Classes = { "fieldLabel" } }, custom, error },
        });
        var dialog = DialogShell.Create(UiStrings.Get("UiAiAddModel"), content, [cancel, confirm]);

        void UpdateSelection()
        {
            error.IsVisible = false;
            confirm.IsEnabled = suggestions.Any(option => option.IsChecked == true)
                || !string.IsNullOrWhiteSpace(custom.Text);
        }

        foreach (var suggestion in suggestions)
            suggestion.IsCheckedChanged += (_, _) => UpdateSelection();
        custom.TextChanged += (_, _) => UpdateSelection();
        confirm.Click += (_, _) =>
        {
            var selected = suggestions.Where(option => option.IsChecked == true)
                .Select(option => (string)option.Content!);
            if (custom.Text is { } model && !string.IsNullOrWhiteSpace(model))
                selected = selected.Append(model);

            if (settings.AddModels(selected) is { } message)
            {
                error.Text = message;
                error.IsVisible = true;
                custom.Focus();
            }
            else
            {
                dialog.Close();
            }
        };
        cancel.Click += (_, _) => dialog.Close();
        dialog.Opened += (_, _) =>
        {
            Control firstInput = suggestions.Length > 0 ? suggestions[0] : custom;
            firstInput.Focus();
        };
        await dialog.ShowDialog(owner);
        (sender as Button)?.Focus();
    }
}
