using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using NootBook.Desktop.Services;

namespace NootBook.Desktop.Views;

/// <summary>
/// Builds dialogs the way design §6 describes: 560px wide (760px wide variant), surface background, 20px title, content,
/// and a bottom action row aligned right with the primary action last. Esc closes with the default result and Enter
/// presses the primary button.
/// </summary>
internal static class DialogShell
{
    internal const double Width = 560;
    internal const double WideWidth = 760;

    /// <summary>Creates the dialog window. Wire button clicks to <c>dialog.Close(result)</c> and show it with ShowDialog.</summary>
    /// <param name="title">Window and heading text.</param>
    /// <param name="body">Content between the heading and the action row.</param>
    /// <param name="actions">Action buttons from left to right; put the primary one last (see <see cref="Primary"/>).</param>
    /// <param name="wide">Use the 760px variant.</param>
    internal static Window Create(string title, Control body, IReadOnlyList<Button> actions, bool wide = false)
    {
        var heading = new TextBlock { Text = title, Classes = { "dialogTitle" } };
        var actionRow = new StackPanel
        {
            Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right,
        };
        foreach (var action in actions)
            actionRow.Children.Add(action);
        var footer = new Border
        {
            BorderThickness = new Thickness(0, 1, 0, 0), Padding = new Thickness(24, 12, 24, 16),
            Child = actionRow, IsVisible = actions.Count > 0,
        };
        footer.Bind(Border.BorderBrushProperty, footer.GetResourceObservable("LineBrush"));
        DockPanel.SetDock(footer, Dock.Bottom);
        DockPanel.SetDock(heading, Dock.Top);
        heading.Margin = new Thickness(24, 20, 24, 8);
        var scroller = new ScrollViewer
        {
            Content = body, Padding = new Thickness(24, 8, 24, 24),
            HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled,
        };
        var dialog = new Window
        {
            // The in-content 20px heading is the visible title; keep the native caption empty to avoid showing it twice.
            Title = string.Empty,
            Width = wide ? WideWidth : Width,
            MaxHeight = 760,
            SizeToContent = SizeToContent.Height,
            CanResize = false,
            CanMinimize = false,
            CanMaximize = false,
            ShowInTaskbar = false,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Content = new DockPanel { Children = { footer, heading, scroller } },
        };
        dialog.Bind(Window.BackgroundProperty, dialog.GetResourceObservable("SurfaceBrush"));
        AutomationProperties.SetName(dialog, title);
        dialog.KeyDown += (_, e) =>
        {
            if (e.Key != Key.Escape)
                return;
            e.Handled = true;
            dialog.Close();
        };
        return dialog;
    }

    /// <summary>Primary (accent) button; pressed by Enter.</summary>
    internal static Button Primary(string text) => new() { Content = text, IsDefault = true, Classes = { "accent" } };

    /// <summary>Plain button for a secondary action that is not a cancel.</summary>
    internal static Button Secondary(string text) => new() { Content = text };

    /// <summary>Borderless 取消 button; pressed by Esc.</summary>
    internal static Button Cancel(string? text = null) =>
        new() { Content = text ?? UiStrings.Get("UiCancel"), IsCancel = true, Classes = { "secondary" } };

    /// <summary>Danger button for confirming a deletion; pressed by Enter.</summary>
    internal static Button Danger(string text) => new() { Content = text, IsDefault = true, Classes = { "danger" } };

    /// <summary>Asks a yes/no question; returns true when the confirm button is used.</summary>
    internal static Task<bool> ConfirmAsync(Window owner, string title, string message, string confirm, bool danger = false,
        bool focusCancel = false)
    {
        var cancel = Cancel();
        var ok = danger ? Danger(confirm) : Primary(confirm);
        var dialog = Create(title, new TextBlock { Text = message, TextWrapping = TextWrapping.Wrap }, [cancel, ok]);
        ok.Click += (_, _) => dialog.Close(true);
        cancel.Click += (_, _) => dialog.Close(false);
        dialog.Opened += (_, _) => (focusCancel ? cancel : ok).Focus();
        return dialog.ShowDialog<bool>(owner);
    }
}

/// <summary>Menu items per design §6: optional icon, a title, and an optional 12px subtitle line.</summary>
internal static class MenuItems
{
    /// <summary>Creates a menu item. <paramref name="iconKey"/> is an <c>Icon*</c> geometry resource.</summary>
    internal static MenuItem Create(Control resourceHost, string title, string? subtitle = null, string? iconKey = null,
        bool danger = false)
    {
        var header = new StackPanel { Spacing = 1 };
        header.Children.Add(new TextBlock { Text = title });
        if (!string.IsNullOrWhiteSpace(subtitle))
            header.Children.Add(new TextBlock { Text = subtitle, Classes = { "menuSubtitle" } });
        var item = new MenuItem { Header = header };
        AutomationProperties.SetName(item, title);
        if (!string.IsNullOrWhiteSpace(subtitle))
            AutomationProperties.SetHelpText(item, subtitle);
        if (iconKey is not null && resourceHost.TryFindResource(iconKey, out var resource) && resource is Geometry geometry)
            item.Icon = new PathIcon { Data = geometry, Width = 18, Height = 18 };
        if (danger)
            item.Classes.Add("danger");
        return item;
    }
}
