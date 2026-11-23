using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Media;
using NootBook.Application.Common;
using NootBook.Application.Media;
using NootBook.Desktop.Services;
using NootBook.Domain.Common;
using NootBook.Domain.Dialogues;
using NootBook.Infrastructure.Media;

namespace NootBook.Desktop.Views;

internal sealed record CardAudioSource(string Path, int Track, long DurationMs, long StartMs, long EndMs);

internal sealed class CardAudioEditor : IDisposable
{
    private readonly CardAudioSource source;
    private readonly FfplayAudioPlayer player = new();
    private readonly AudioRangeEditor range;
    private readonly TextBlock status = new() { TextWrapping = TextWrapping.Wrap };
    private readonly Button preview = new() { Classes = { "toolIcon" } };
    private string? previewFile;
    private long initialStart;
    private long initialEnd;

    internal StackPanel Panel { get; } = new() { Spacing = 6 };
    internal bool IsPreviewing { get; private set; }
    internal bool HasChanges => range.StartMs != initialStart || range.EndMs != initialEnd;
    internal event Action? PreviewStateChanged;

    internal CardAudioEditor(Window owner, CardAudioSource source, AudioClip? existing, CancellationToken token)
    {
        this.source = source;
        initialStart = existing?.StartMs ?? source.StartMs;
        initialEnd = existing?.EndMs ?? source.EndMs;
        range = new AudioRangeEditor(initialStart, initialEnd, source.DurationMs);
        initialStart = range.StartMs;
        initialEnd = range.EndMs;
        var label = UiStrings.Get("UiAudioPreview");
        AutomationProperties.SetName(preview, label);
        ToolTip.SetTip(preview, label);
        preview.Content = new PathIcon { Width = 16, Height = 16, Data = (Geometry?)owner.FindResource("IconPlay") };
        AutomationProperties.SetLiveSetting(status, AutomationLiveSetting.Polite);
        var header = new Grid { ColumnDefinitions = new("*,Auto") };
        header.Children.Add(new TextBlock { Text = UiStrings.Get("UiCardAudioClip"), FontWeight = FontWeight.SemiBold, VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center });
        Grid.SetColumn(preview, 1);
        header.Children.Add(preview);
        Panel.Children.Add(header);
        Panel.Children.Add(range);
        Panel.Children.Add(status);
        preview.Click += async (_, _) =>
        {
            if (IsPreviewing)
                return;
            IsPreviewing = true;
            preview.IsEnabled = false;
            PreviewStateChanged?.Invoke();
            try
            {
                var range = ReadRange();
                if (!await MediaRuntimeView.EnsureAudioExtractionAsync(owner))
                    return;
                status.Text = UiStrings.Get("UiCardAudioPreparing");
                StopPreview();
                var path = Path.Combine(Path.GetTempPath(), $"nootbook-card-{Guid.NewGuid():N}.wav");
                await ExtractAsync(range, path, token);
                previewFile = path;
                token.ThrowIfCancellationRequested();
                player.Play(path);
                status.Text = UiStrings.Get("UiAudioPreviewReady");
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested) { StopPreview(); }
            catch (Exception exception) { ReportError(exception); }
            finally
            {
                IsPreviewing = false;
                if (!token.IsCancellationRequested)
                {
                    preview.IsEnabled = true;
                    PreviewStateChanged?.Invoke();
                }
            }
        };
    }

    private TimeRange ReadRange()
    {
        var (a, b) = (range.StartMs, range.EndMs);
        if (a < 0 || b <= a || source.DurationMs > 0 && b > source.DurationMs)
            throw new UiException("UiAudioRangeInvalid");
        return TimeRange.FromMilliseconds(a, b);
    }

    internal async Task<AudioClip?> SaveAsync(Window owner, string directory, Guid cardId, CancellationToken token)
    {
        var range = ReadRange();
        if (!await MediaRuntimeView.EnsureAudioExtractionAsync(owner))
            return null;
        status.Text = UiStrings.Get("UiCardAudioPreparing");
        StopPreview();
        var relative = $"audio/card-{cardId:N}-{Guid.NewGuid():N}.wav";
        var path = Path.Combine(directory, relative);
        try
        {
            var extracted = await ExtractAsync(range, path, token);
            return new AudioClip(relative, await Sha256.OfFileAsync(path, token), range.StartMs, range.EndMs, extracted.DurationMs);
        }
        catch
        {
            Delete(path);
            throw;
        }
    }

    private Task<ExtractedAudio> ExtractAsync(TimeRange range, string path, CancellationToken token)
    {
        var probe = new FfprobeMediaProbe(MediaToolLocator.Resolve("ffprobe"));
        return new FfmpegAudioClipExtractor(MediaToolLocator.Resolve("ffmpeg"), probe)
            .ExtractAsync(new AudioClipRequest(source.Path, range, source.Track, AudioFormat.Wav, path), token);
    }

    internal void ReportError(Exception exception) =>
        status.Text = string.Format(UiStrings.Get("UiAudioAdjustFailed"), UiStrings.ErrorDetail(exception));

    internal static void Delete(string path)
    {
        try { File.Delete(path); }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            DesktopDiagnostics.Failure("Could not remove a temporary card audio clip.", exception);
        }
    }

    private void StopPreview()
    {
        player.Stop();
        if (previewFile is not { } path)
            return;
        previewFile = null;
        Delete(path);
    }

    public void Dispose()
    {
        StopPreview();
        player.Dispose();
    }
}
