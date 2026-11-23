using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using NootBook.Desktop.Services;
using NootBook.Desktop.ViewModels;

namespace NootBook.Desktop.Views;

/// <summary>Local AI provider settings.</summary>
public partial class AiSettingsView : UserControl
{
    /// <summary>Creates the view.</summary>
    public AiSettingsView() => InitializeComponent();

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
        AutomationProperties.SetLiveSetting(error, AutomationLiveSetting.Polite);
        var confirm = new Button
        {
            Content = UiStrings.Get("UiAiConfirmModels"), IsDefault = true, IsEnabled = false, Classes = { "accent" },
        };
        var cancel = new Button { Content = UiStrings.Get("UiCancel"), IsCancel = true };
        var content = new StackPanel { Spacing = 16 };
        if (suggestions.Length > 0)
        {
            var choices = new StackPanel { Spacing = 4 };
            choices.Children.Add(new TextBlock
            {
                Text = UiStrings.Get("UiAiSuggestedModels"), FontWeight = FontWeight.SemiBold,
            });
            foreach (var suggestion in suggestions)
                choices.Children.Add(suggestion);
            content.Children.Add(choices);
        }
        content.Children.Add(new StackPanel
        {
            Spacing = 6,
            Children = { new TextBlock { Text = customLabel }, custom, error },
        });
        content.Children.Add(new StackPanel
        {
            Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Spacing = 8,
            Children = { cancel, confirm },
        });
        var dialog = new Window
        {
            Title = UiStrings.Get("UiAiAddModel"), Width = 440, SizeToContent = SizeToContent.Height,
            CanResize = false, WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Content = new Border { Padding = new Thickness(24), Child = content },
        };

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
