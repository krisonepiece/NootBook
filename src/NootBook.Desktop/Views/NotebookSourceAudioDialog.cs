using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using NootBook.Application.Notebooks.BuildNotebook;
using NootBook.Desktop.Services;
using NootBook.Desktop.ViewModels;

namespace NootBook.Desktop.Views;

internal static class NotebookSourceAudioDialog
{
    internal static async Task ShowAsync(Window owner, NotebookViewModel notebook, Guid? sourceId, string path)
    {
        if (!await MediaRuntimeView.EnsureAudioExtractionAsync(owner))
            return;
        var padding = new NumericUpDown
        {
            Minimum = 0, Maximum = BuildNotebookRequest.MaxPaddingMs, Increment = 50,
            Width = 150, FormatString = "0", Value = await notebook.AudioPaddingForNotebookAsync(),
            HorizontalAlignment = HorizontalAlignment.Left,
        };
        AutomationProperties.SetName(padding, UiStrings.Get("UiAudioPadding"));
        var status = new TextBlock { TextWrapping = TextWrapping.Wrap };
        AutomationProperties.SetLiveSetting(status, AutomationLiveSetting.Polite);
        var preview = new Button { Content = UiStrings.Get("UiAudioPreview"), HorizontalAlignment = HorizontalAlignment.Left };
        var apply = DialogShell.Primary(UiStrings.Get("UiNotebookEditorRecutAudio"));
        apply.IsEnabled = false;
        var close = DialogShell.Cancel();
        var panel = new StackPanel { Spacing = 8 };
        panel.Children.Add(new TextBlock { Text = Path.GetFileName(path), Classes = { "muted" }, TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 0, 0, 8) });
        panel.Children.Add(new TextBlock { Text = UiStrings.Get("UiAudioPadding"), Classes = { "fieldLabel" } });
        panel.Children.Add(padding);
        panel.Children.Add(new TextBlock { Text = UiStrings.Get("UiAudioPaddingHelp"), Classes = { "caption" }, TextWrapping = TextWrapping.Wrap });
        panel.Children.Add(preview);
        panel.Children.Add(status);
        var dialog = DialogShell.Create(UiStrings.Get("UiNotebookEditorRecutAudio"), panel, [close, apply]);
        SourceAudioPreview? draft = null;
        var busy = false;
        using var lifetime = new CancellationTokenSource();
        void SetBusy(bool value)
        {
            busy = value;
            padding.IsEnabled = preview.IsEnabled = close.IsEnabled = !value;
            apply.IsEnabled = !value && draft is not null;
        }

        padding.ValueChanged += (_, _) => { draft = null; apply.IsEnabled = false; status.Text = null; };
        preview.Click += async (_, _) =>
        {
            if (busy || !SettingsView.TryReadWholeNumber(padding, out var value))
                return;
            draft = null;
            SetBusy(true);
            status.Text = UiStrings.Get("UiAudioReadingMedia");
            try
            {
                draft = await notebook.PreviewSourceAudioAsync(sourceId, path, value, lifetime.Token);
                status.Text = string.Format(UiStrings.Get("UiNotebookRecutPreviewCount"), draft.DialogueCount);
            }
            catch (Exception error)
            {
                status.Text = string.Format(UiStrings.Get("UiAudioAdjustFailed"), UiStrings.ErrorDetail(error));
            }
            finally { SetBusy(false); }
        };
        apply.Click += async (_, _) =>
        {
            if (busy || draft is null)
                return;
            SetBusy(true);
            status.Text = UiStrings.Get("UiAudioReadingMedia");
            try
            {
                await notebook.SaveSourceAudioAsync(draft, lifetime.Token);
                SetBusy(false);
                dialog.Close();
            }
            catch (Exception error)
            {
                draft = null;
                status.Text = string.Format(UiStrings.Get("UiAudioAdjustFailed"), UiStrings.ErrorDetail(error));
                SetBusy(false);
            }
        };
        close.Click += (_, _) => dialog.Close();
        dialog.Closing += (_, args) => args.Cancel = busy;
        try { await dialog.ShowDialog(owner); }
        finally { notebook.ClearAudioPreview(); }
    }
}
