using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Data;
using Avalonia.Media;
using Avalonia.Threading;
using NootBook.Desktop.Services;
using NootBook.Infrastructure.Media;

namespace NootBook.Desktop.Views;

internal sealed class LocalSubtitleDialog : Window
{
    private readonly ListBox cues = new()
    {
        [AutomationProperties.NameProperty] = UiStrings.Get("UiSubtitles"),
        ItemTemplate = new FuncDataTemplate<EditableSubtitleCue>((_, _) => new StackPanel
        {
            Spacing = 2,
            Children =
            {
                new TextBlock { Classes = { "muted" }, [!TextBlock.TextProperty] = new Binding(nameof(EditableSubtitleCue.Range)) },
                new TextBlock
                {
                    TextTrimming = TextTrimming.CharacterEllipsis,
                    [!TextBlock.TextProperty] = new Binding(nameof(EditableSubtitleCue.Text)),
                },
            },
        }, supportsRecycling: true),
    };
    private readonly TextBlock status = new()
    {
        TextWrapping = TextWrapping.Wrap,
        [AutomationProperties.LiveSettingProperty] = AutomationLiveSetting.Polite,
    };
    private readonly ProgressBar progress = new() { IsVisible = false, Maximum = 1 };
    private readonly Button retry = new() { Content = UiStrings.Get("UiSubtitleGenerationRetry"), IsVisible = false };
    private readonly Button use = new() { Classes = { "accent" }, IsEnabled = false };
    private readonly Grid preview;
    private readonly TaskCompletionSource<string?> completion = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private Task generation = Task.CompletedTask;
    private EditableSubtitleCue[] result = [];
    private string? accepted;

    private LocalSubtitleDialog(string acceptLabel)
    {
        Title = UiStrings.Get("UiGenerateSubtitles");
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Width = 720;
        Height = 500;
        MinWidth = 520;
        MinHeight = 375;
        use.Content = UiStrings.Get(acceptLabel);
        var cancel = new Button { Content = UiStrings.Get("UiCancel"), IsCancel = true };
        cancel.Click += (_, _) => Close();
        use.Click += (_, _) => AcceptPreview();

        var editor = new StackPanel
        {
            Spacing = 10,
            Children =
            {
                Field("UiSubtitleCueStart", nameof(EditableSubtitleCue.Start)),
                Field("UiSubtitleCueEnd", nameof(EditableSubtitleCue.End)),
                Field("UiSubtitleCueText", nameof(EditableSubtitleCue.Text), multiline: true),
            },
        };
        cues.SelectionChanged += (_, _) =>
        {
            editor.DataContext = cues.SelectedItem;
            editor.IsEnabled = cues.SelectedItem is not null;
        };
        var editorScroll = new ScrollViewer { Content = editor, HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled };
        Grid.SetColumn(editorScroll, 1);
        preview = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("*,*"),
            ColumnSpacing = 12,
            IsVisible = false,
            Children = { cues, editorScroll },
        };
        var header = new StackPanel
        {
            Spacing = 6, Margin = new Thickness(0, 0, 0, 12),
            Children =
            {
                new TextBlock { Text = UiStrings.Get("UiSubtitleLocalScope"), Classes = { "muted" }, TextWrapping = TextWrapping.Wrap },
                status,
                progress,
            },
        };
        var actions = new WrapPanel { ItemSpacing = 8, LineSpacing = 6, Children = { cancel, retry, use } };
        DockPanel.SetDock(header, Dock.Top);
        DockPanel.SetDock(actions, Dock.Bottom);
        actions.Margin = new Thickness(0, 12, 0, 0);
        Content = new DockPanel { Margin = new Thickness(20), Children = { header, actions, preview } };
    }

    internal static async Task<string?> ShowAsync(Window owner, string videoPath, string? language,
        bool allowOwnerInteraction = false, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var dialog = new LocalSubtitleDialog(allowOwnerInteraction ? "UiImportSubtitlesAction" : "UiSubtitleUsePreview");
        using var lifetime = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        void Begin() => dialog.generation = dialog.GenerateAsync(videoPath, language, lifetime.Token);
        dialog.Opened += (_, _) => Begin();
        dialog.retry.Click += (_, _) => Begin();
        dialog.Closed += (_, _) =>
        {
            lifetime.Cancel();
            dialog.completion.TrySetResult(dialog.accepted);
        };
        using var cancelWithOwner = cancellationToken.Register(() => Dispatcher.UIThread.Post(() =>
        {
            if (dialog.IsVisible)
                dialog.Close();
        }));
        if (allowOwnerInteraction)
            dialog.Show(owner);
        else
            await dialog.ShowDialog(owner);

        var accepted = await dialog.completion.Task;
        await dialog.generation;
        cancellationToken.ThrowIfCancellationRequested();
        return accepted;
    }

    private async Task GenerateAsync(string videoPath, string? language, CancellationToken token)
    {
        retry.IsVisible = false;
        status.Text = null;
        try
        {
            token.ThrowIfCancellationRequested();
            if (!File.Exists(videoPath))
            {
                status.Text = UiStrings.Get("UiNewMediaMissing");
                retry.IsVisible = true;
                return;
            }
            if (!await MediaRuntimeView.EnsureAudioExtractionAsync(this))
            {
                if (!token.IsCancellationRequested)
                    retry.IsVisible = true;
                return;
            }
            token.ThrowIfCancellationRequested();
            var service = new LocalSubtitleTranscriber();
            progress.IsVisible = true;
            if (!service.IsModelReady)
            {
                status.Text = UiStrings.Get("UiSubtitleModelDownloading");
                progress.IsIndeterminate = false;
                progress.Value = 0;
                var download = new Progress<double>(value =>
                {
                    if (!token.IsCancellationRequested && !progress.IsIndeterminate)
                        progress.Value = Math.Clamp(value, 0, 1);
                });
                await service.EnsureModelAsync(download, token);
            }
            token.ThrowIfCancellationRequested();
            status.Text = UiStrings.Get("UiSubtitleRecognizing");
            progress.IsIndeterminate = true;
            var transcript = await service.TranscribeAsync(videoPath, language, token);
            token.ThrowIfCancellationRequested();
            if (transcript.Count == 0)
            {
                status.Text = UiStrings.Get("UiSubtitleNoSpeech");
                return;
            }
            result = transcript.Select(cue => new EditableSubtitleCue(cue)).ToArray();
            cues.ItemsSource = result;
            cues.SelectedIndex = 0;
            preview.IsVisible = use.IsEnabled = true;
            status.Text = string.Format(UiStrings.Get("UiSubtitleGeneratedPreview"), result.Length);
        }
        catch (Exception) when (token.IsCancellationRequested) { }
        catch (Exception exception)
        {
            status.Text = string.Format(UiStrings.Get("UiSubtitleGenerationFailed"), UiStrings.ErrorDetail(exception));
            DesktopDiagnostics.Failure(status.Text, exception);
            retry.IsVisible = true;
        }
        finally
        {
            if (!token.IsCancellationRequested)
                progress.IsVisible = false;
        }
    }

    private void AcceptPreview()
    {
        var srt = new string[result.Length];
        for (var index = 0; index < result.Length; index++)
        {
            var cue = result[index];
            if (cue.ToSrt(index + 1) is not { } block)
            {
                status.Text = string.Format(UiStrings.Get("UiSubtitleCueInvalid"), index + 1);
                cues.SelectedIndex = index;
                cues.ScrollIntoView(cue);
                return;
            }
            srt[index] = block;
        }
        accepted = string.Join("\n\n", srt);
        Close();
    }

    private static StackPanel Field(string label, string property, bool multiline = false)
    {
        var name = UiStrings.Get(label);
        var input = new TextBox
        {
            AcceptsReturn = multiline,
            MinHeight = multiline ? 100 : 0,
            TextWrapping = multiline ? TextWrapping.Wrap : TextWrapping.NoWrap,
            [AutomationProperties.NameProperty] = name,
            [!TextBox.TextProperty] = new Binding(property)
            {
                Mode = BindingMode.TwoWay,
                UpdateSourceTrigger = UpdateSourceTrigger.PropertyChanged,
            },
        };
        return new StackPanel { Spacing = 4, Children = { new TextBlock { Text = name }, input } };
    }
}
