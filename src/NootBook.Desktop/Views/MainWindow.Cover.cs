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
    private async Task ShowCoverSearchAsync(string suggestedQuery, Func<byte[], Task> applyImage, bool pasteImmediately)
    {
        // 搜尋封面… (design: left column search + paste, right column 2:3 preview; footer 取消 · 套用封面).
        var query = new TextBox { Text = suggestedQuery };
        AutomationProperties.SetName(query, UiStrings.Get("UiCoverSearchTitle"));
        var google = new Button { Content = UiStrings.Get("UiCoverSearchGoogle"), HorizontalAlignment = HorizontalAlignment.Left };
        var paste = new Button { Content = UiStrings.Get("UiPasteCover") };
        var cancel = DialogShell.Cancel();
        var apply = DialogShell.Primary(UiStrings.Get("UiApplyCover"));
        apply.IsEnabled = false;
        var status = new TextBlock { TextWrapping = TextWrapping.Wrap, IsVisible = false, FontSize = 13 };
        AutomationProperties.SetLiveSetting(status, AutomationLiveSetting.Polite);
        var preview = new Image { Stretch = Stretch.UniformToFill };
        var empty = new TextBlock { Text = UiStrings.Get("UiCoverPreviewEmpty"), HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Center,
            Margin = new Thickness(12), FontSize = 13 };
        empty.Bind(TextBlock.ForegroundProperty, empty.GetResourceObservable("SecondaryTextBrush"));
        var previewBox = new Border { Width = 160, Height = 237, CornerRadius = new CornerRadius(8), ClipToBounds = true,
            Child = new Grid { Children = { preview, empty } } };
        previewBox.Bind(Border.BackgroundProperty, previewBox.GetResourceObservable("Surface2Brush"));
        var form = new StackPanel
        {
            Spacing = 12,
            Children =
            {
                new StackPanel { Spacing = 6, Children = { new TextBlock { Text = UiStrings.Get("UiCoverSearchTitle"), Classes = { "fieldLabel" } }, query } },
                google,
                new TextBlock { Text = UiStrings.Get("UiCoverClipboardHelp"), Classes = { "muted" }, TextWrapping = TextWrapping.Wrap },
                new WrapPanel
                {
                    ItemSpacing = 10, LineSpacing = 8,
                    Children = { paste, new TextBlock { Text = UiStrings.Get("UiCoverPasteShortcut"), Classes = { "caption" }, VerticalAlignment = VerticalAlignment.Center } },
                },
                status,
            },
        };
        var figure = new StackPanel
        {
            Spacing = 6, Width = 160,
            Children = { previewBox, new TextBlock { Text = UiStrings.Get("UiCoverCropHint"), Classes = { "caption" }, TextWrapping = TextWrapping.Wrap } },
        };
        Grid.SetColumn(figure, 1);
        Bitmap? candidate = null;
        var closed = false;
        var dialog = DialogShell.Create(UiStrings.Get("UiSearchCover"),
            new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), ColumnSpacing = 24, Children = { form, figure } },
            [cancel, apply]);
        void ShowStatus(string key, bool error)
        {
            status.Text = UiStrings.Get(key);
            status.IsVisible = true;
            status.Bind(TextBlock.ForegroundProperty, status.GetResourceObservable(error ? "DangerBrush" : "SecondaryTextBrush"));
        }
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
                    ShowStatus("UiCoverSearchFailed", error: true);
            }
            catch (Exception exception)
            {
                ShowStatus("UiCoverSearchFailed", error: true);
                DesktopDiagnostics.Failure(status.Text!, exception);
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
                    ShowStatus("UiCoverClipboardEmpty", error: true);
                    return;
                }
                preview.Source = null;
                candidate?.Dispose();
                candidate = image;
                preview.Source = candidate;
                empty.IsVisible = false;
                apply.IsEnabled = true;
                ShowStatus("UiCoverPreviewHelp", error: false);
            }
            catch (Exception exception)
            {
                if (!closed) ShowStatus("UiCoverClipboardFailed", error: true);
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
