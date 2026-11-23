using System.Globalization;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Interactivity;

namespace NootBook.Desktop.Views;

internal partial class VideoStudyWindow
{
    private void OnSpeedPreset(object? sender, RoutedEventArgs e)
    {
        if (sender is MenuItem { Tag: string value } &&
            decimal.TryParse(value, NumberStyles.Number, CultureInfo.InvariantCulture, out var speed))
            Speed.Value = Math.Clamp(speed, Speed.Minimum, Speed.Maximum);
    }

    /// <summary>Icon-only tool buttons carry their changing label as tooltip and accessible name.</summary>
    private static void SetToolLabel(Button button, string label, bool active = false, string? tip = null)
    {
        AutomationProperties.SetName(button, label);
        ToolTip.SetTip(button, tip ?? label);
        button.Classes.Set("accent", active);
    }
}
