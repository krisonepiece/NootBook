using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using NootBook.Application.Analysis;
using NootBook.Desktop.Services;

namespace NootBook.Desktop.Views;

/// <summary>
/// Shows which AI provider and model a task will use as a single line; the provider and model
/// choices live in a popup behind an icon button so AI dialogs stay focused on the task.
/// </summary>
internal sealed class AiModelPicker : StackPanel
{
    private readonly IReadOnlyList<AiProfile> profiles;
    private readonly ComboBox connections = new() { HorizontalAlignment = HorizontalAlignment.Stretch };
    private readonly ComboBox models = new() { HorizontalAlignment = HorizontalAlignment.Stretch };
    private readonly TextBlock summary = new()
    {
        VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis, Classes = { "cardHint" },
    };
    private bool updatingModels;

    internal AiProfile? Profile => connections.SelectedIndex >= 0 ? profiles[connections.SelectedIndex] : null;
    internal string? Model => models.SelectedItem as string;
    internal event EventHandler? SelectionChanged;

    internal AiModelPicker(IReadOnlyList<AiProfile> profiles)
    {
        this.profiles = profiles;
        Orientation = Orientation.Horizontal;
        Spacing = 4;
        var multipleConnections = profiles.ToLookup(profile => profile.Provider);
        var labels = profiles.Select(profile => multipleConnections[profile.Provider].Count() > 1
            ? $"{profile.Provider} · {profile.Name}" : profile.Provider.ToString()).ToArray();
        connections.ItemsSource = labels;

        var popup = new StackPanel { Spacing = 6, Width = 260 };
        AddField(popup, "UiProvider", connections);
        AddField(popup, "UiAnalysisModel", models);
        var settingsLabel = UiStrings.Get("UiAiSettingsButton");
        var settings = new Button
        {
            Classes = { "toolIcon" },
            Content = new PathIcon { Data = (Geometry?)Avalonia.Application.Current?.FindResource("IconGenerate") },
            Flyout = new Flyout { Content = popup, Placement = PlacementMode.BottomEdgeAlignedLeft },
        };
        AutomationProperties.SetName(settings, settingsLabel);
        ToolTip.SetTip(settings, settingsLabel);
        Children.Add(settings);
        Children.Add(summary);

        connections.SelectionChanged += (_, _) =>
        {
            updatingModels = true;
            models.ItemsSource = Profile?.Models;
            models.SelectedIndex = Profile is null ? -1 : 0;
            updatingModels = false;
            UpdateSummary(labels);
            SelectionChanged?.Invoke(this, EventArgs.Empty);
        };
        models.SelectionChanged += (_, _) =>
        {
            if (updatingModels)
                return;
            UpdateSummary(labels);
            SelectionChanged?.Invoke(this, EventArgs.Empty);
        };
        if (profiles.Count > 0)
            connections.SelectedIndex = Math.Max(0, profiles.ToList().FindIndex(profile => profile.IsActive));
        UpdateSummary(labels);
    }

    private void UpdateSummary(IReadOnlyList<string> labels)
    {
        summary.Text = connections.SelectedIndex >= 0
            ? string.Format(UiStrings.Get("UiAiUsing"), labels[connections.SelectedIndex], Model ?? "—")
            : UiStrings.Get("UiAiNotConfigured");
        ToolTip.SetTip(summary, summary.Text);
    }

    private static void AddField(Panel panel, string key, ComboBox input)
    {
        var label = UiStrings.Get(key);
        AutomationProperties.SetName(input, label);
        panel.Children.Add(new TextBlock { Text = label, Classes = { "sectionLabel" } });
        panel.Children.Add(input);
    }
}
