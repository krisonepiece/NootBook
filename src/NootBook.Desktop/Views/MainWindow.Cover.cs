using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using NootBook.Desktop.Services;

namespace NootBook.Desktop.Views;

public partial class MainWindow
{
    private async Task ShowCoverSearchAsync(string title, string suggestedQuery, Func<byte[], Task> applyImage, bool pasteImmediately)
    {
        var query = new TextBox { Text = suggestedQuery };
        AutomationProperties.SetName(query, UiStrings.Get("UiCoverSearchTitle"));
        var google = new Button { Content = UiStrings.Get("UiCoverSearchGoogle") };
        var paste = new Button { Content = UiStrings.Get("UiPasteCover") };
        var apply = new Button { Content = UiStrings.Get("UiApplyCover"), IsEnabled = false, IsDefault = true, Classes = { "accent" } };
        var cancel = new Button { Content = UiStrings.Get("UiCancel"), IsCancel = true };
        var status = new TextBlock { Text = UiStrings.Get("UiCoverClipboardHelp"), TextWrapping = TextWrapping.Wrap };
        AutomationProperties.SetLiveSetting(status, AutomationLiveSetting.Polite);
        var preview = new Image { Stretch = Stretch.UniformToFill };
        var empty = new TextBlock { Text = UiStrings.Get("UiCoverPreviewEmpty"), HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Center,
            Margin = new Thickness(12) };
        Bitmap? candidate = null;
        var closed = false;
        var dialog = new Window
        {
            Title = UiStrings.Get("UiSearchCover"), Width = 560, SizeToContent = SizeToContent.Height, MaxHeight = 760,
            MinWidth = 440, MinHeight = 480,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Content = new ScrollViewer
            {
            HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled,
            Content = new StackPanel
            {
                Margin = new Thickness(24), Spacing = 12,
                Children =
                {
                    new TextBlock { Text = title, FontSize = 20, FontWeight = FontWeight.SemiBold, TextWrapping = TextWrapping.Wrap },
                    new TextBlock { Text = UiStrings.Get("UiCoverSearchTitle") }, query,
                    google,
                    status, paste,
                    new Border { Width = 192, Height = 288, HorizontalAlignment = HorizontalAlignment.Center,
                        CornerRadius = new CornerRadius(8), ClipToBounds = true,
                        Background = this.FindResource(ActualThemeVariant, "ShelfIconSurfaceBrush") as IBrush,
                        Child = new Grid { Children = { preview, empty } } },
                    new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right,
                        Children = { apply, cancel } },
                },
            },
            },
        };
        void UpdateSearchButtons()
        {
            google.IsEnabled = !string.IsNullOrWhiteSpace(query.Text);
        }
        UpdateSearchButtons();
        query.TextChanged += (_, _) => UpdateSearchButtons();
        async Task SearchAsync()
        {
            try
            {
                if (!string.IsNullOrWhiteSpace(query.Text) && !await Launcher.LaunchUriAsync(CoverSearch.Url(query.Text)))
                    status.Text = UiStrings.Get("UiCoverSearchFailed");
            }
            catch (Exception exception)
            {
                status.Text = UiStrings.Get("UiCoverSearchFailed");
                DesktopDiagnostics.Failure(status.Text, exception);
            }
        }
        async Task PasteAsync()
        {
            if (!paste.IsEnabled) return;
            paste.IsEnabled = false;
            try
            {
                var image = dialog.Clipboard is { } clipboard ? await clipboard.TryGetBitmapAsync() : null;
                if (closed) { image?.Dispose(); return; }
                if (image is null)
                {
                    status.Text = UiStrings.Get("UiCoverClipboardEmpty");
                    return;
                }
                preview.Source = null;
                candidate?.Dispose();
                candidate = image;
                preview.Source = candidate;
                empty.IsVisible = false;
                apply.IsEnabled = true;
                status.Text = UiStrings.Get("UiCoverPreviewHelp");
            }
            catch (Exception exception)
            {
                if (!closed) status.Text = UiStrings.Get("UiCoverClipboardFailed");
                DesktopDiagnostics.Failure("Could not read clipboard cover.", exception);
            }
            finally { if (!closed) paste.IsEnabled = true; }
        }
        google.Click += async (_, _) => await SearchAsync();
        paste.Click += async (_, _) => await PasteAsync();
        dialog.KeyDown += async (_, e) =>
        {
            if (e.Key == Key.V && e.KeyModifiers == KeyModifiers.Control && !query.IsKeyboardFocusWithin)
            {
                e.Handled = true;
                await PasteAsync();
            }
        };
        apply.Click += (_, _) => dialog.Close(true);
        cancel.Click += (_, _) => dialog.Close(false);
        dialog.Closed += (_, _) => closed = true;
        dialog.Opened += async (_, _) =>
        {
            if (pasteImmediately) { paste.Focus(); await PasteAsync(); }
            else { query.Focus(); query.SelectAll(); }
        };
        try
        {
            if (await dialog.ShowDialog<bool>(this) && candidate is not null)
            {
                using var stream = new MemoryStream();
                candidate.Save(stream, PngBitmapEncoderOptions.Default);
                await applyImage(stream.ToArray());
            }
        }
        finally
        {
            preview.Source = null;
            candidate?.Dispose();
        }
    }
}
