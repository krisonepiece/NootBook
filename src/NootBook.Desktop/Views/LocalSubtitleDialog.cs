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

/// <summary>「產生字幕」 dialog (DialogShell, wide): transcribes a video locally, then lets the user fix cues before accepting.</summary>
internal sealed class LocalSubtitleDialog
{
    private readonly Window window;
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
    private readonly Button retry = DialogShell.Secondary(UiStrings.Get("UiSubtitleGenerationRetry"));
    private readonly Button use;
    private readonly Grid preview;
    private readonly TaskCompletionSource<string?> completion = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private Task generation = Task.CompletedTask;
    private EditableSubtitleCue[] result = [];
    private string? accepted;

    private LocalSubtitleDialog(string acceptLabel)
    {
        retry.IsVisible = false;
        use = DialogShell.Primary(UiStrings.Get(acceptLabel));
        use.IsEnabled = false;
        var cancel = DialogShell.Cancel();
        use.Click += (_, _) => AcceptPreview();

        var editor = new StackPanel
        {
            Spacing = 16,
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
            ColumnSpacing = 24,
            Height = 340,
            Margin = new Thickness(0, 8, 0, 0),
            IsVisible = false,
            Children = { cues, editorScroll },
        };
        var body = new StackPanel
        {
            Spacing = 8,
            Children =
            {
                new TextBlock { Text = UiStrings.Get("UiSubtitleLocalScope"), Classes = { "muted" }, TextWrapping = TextWrapping.Wrap },
                status,
                progress,
                preview,
            },
        };
        window = DialogShell.Create(UiStrings.Get("UiGenerateSubtitles"), body, [cancel, retry, use], wide: true);
        cancel.Click += (_, _) => window.Close();
    }

    internal static async Task<string?> ShowAsync(Window owner, string videoPath, string? language,
        bool allowOwnerInteraction = false, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var dialog = new LocalSubtitleDialog(allowOwnerInteraction ? "UiImportSubtitlesAction" : "UiSubtitleUsePreview");
        using var lifetime = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        void Begin() => dialog.generation = dialog.GenerateAsync(videoPath, language, lifetime.Token);
        dialog.window.Opened += (_, _) => Begin();
        dialog.retry.Click += (_, _) => Begin();
        dialog.window.Closed += (_, _) =>
        {
            lifetime.Cancel();
            dialog.completion.TrySetResult(dialog.accepted);
        };
        using var cancelWithOwner = cancellationToken.Register(() => Dispatcher.UIThread.Post(() =>
        {
            if (dialog.window.IsVisible)
                dialog.window.Close();
        }));
        if (allowOwnerInteraction)
            dialog.window.Show(owner);
        else
            await dialog.window.ShowDialog(owner);

        var accepted = await dialog.completion.Task;
        await dialog.generation;
        cancellationToken.ThrowIfCancellationRequested();
        return accepted;
    }

    private async Task GenerateAsync(string videoPath, string? language, CancellationToken token)
    {
        retry.IsVisible = false;
        status.Text = null;
        var downloading = false;
        try
        {
            token.ThrowIfCancellationRequested();
            if (!File.Exists(videoPath))
            {
                status.Text = UiStrings.Get("UiNewMediaMissing");
                retry.IsVisible = true;
                return;
            }
            if (!await MediaRuntimeView.EnsureAudioExtractionAsync(window))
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
                downloading = true;
                await service.EnsureModelAsync(download, token);
                downloading = false;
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
            status.Text = string.Format(UiStrings.Get("UiSubtitleGenerationFailed"), FailureReason(exception, downloading));
            DesktopDiagnostics.Failure(status.Text, exception);
            retry.IsVisible = true;
        }
        finally
        {
            if (!token.IsCancellationRequested)
                progress.IsVisible = false;
        }
    }

    internal static string FailureReason(Exception exception, bool downloading) => exception switch
    {
        LocalSubtitleTranscriber.MissingVisualCppException => UiStrings.Get("UiSubtitleNeedsVisualCpp"),
        PlatformNotSupportedException => UiStrings.Get("UiSubtitleUnsupported"),
        _ when downloading => UiStrings.DownloadFailureReason(exception),
        InvalidDataException => UiStrings.Get("UiSubtitleNoSpeech"),
        _ => UiStrings.ErrorDetail(exception)
    };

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
        window.Close();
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
        return new StackPanel { Spacing = 6, Children = { new TextBlock { Text = name, Classes = { "fieldLabel" } }, input } };
    }
}
