using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using NootBook.Desktop.Services;

namespace NootBook.Desktop.Views;

/// <summary>
/// Picks an audio clip range on a short timeline: two draggable handles plus 0.1 s nudge buttons,
/// so nobody has to type millisecond values.
/// </summary>
internal sealed class AudioRangeEditor : StackPanel
{
    private const long NudgeMs = 100;
    private const double HandleWidth = 12;
    private readonly long viewStart;
    private readonly long viewEnd;
    private readonly Canvas track = new() { Height = 36, ClipToBounds = false, Background = Brushes.Transparent, Cursor = new Cursor(StandardCursorType.Hand) };
    private readonly Border rail = new() { Height = 6, CornerRadius = new CornerRadius(3) };
    private readonly Border selection = new() { Height = 6, CornerRadius = new CornerRadius(3) };
    private readonly Border startHandle = Handle();
    private readonly Border endHandle = Handle();
    private readonly TextBlock startText = TimeText();
    private readonly TextBlock endText = TimeText();
    private Border? dragging;
    private long startMs;
    private long endMs;

    internal long StartMs => startMs;
    internal long EndMs => endMs;
    internal event EventHandler? RangeChanged;

    /// <param name="start">Initial clip start in ms.</param>
    /// <param name="end">Initial clip end in ms.</param>
    /// <param name="durationMs">Media duration, or a non-positive value when unknown.</param>
    internal AudioRangeEditor(long start, long end, long durationMs)
    {
        Spacing = 6;
        var maximum = durationMs > 0 ? durationMs : long.MaxValue;
        var context = Math.Max(2000, (end - start) / 2);
        viewStart = Math.Max(0, start - context);
        viewEnd = Math.Min(maximum, end + context);
        if (viewEnd <= viewStart) viewEnd = viewStart + 1000;
        startMs = Math.Clamp(start, viewStart, viewEnd);
        endMs = Math.Clamp(end, startMs + 1, viewEnd);

        rail.Bind(Border.BackgroundProperty, rail.GetResourceObservable("LineStrongBrush"));
        selection.Bind(Border.BackgroundProperty, selection.GetResourceObservable("AccentBrush"));
        startHandle.Bind(Border.BorderBrushProperty, startHandle.GetResourceObservable("AccentBrush"));
        endHandle.Bind(Border.BorderBrushProperty, endHandle.GetResourceObservable("AccentBrush"));
        startHandle.Bind(Border.BackgroundProperty, startHandle.GetResourceObservable("SurfaceBrush"));
        endHandle.Bind(Border.BackgroundProperty, endHandle.GetResourceObservable("SurfaceBrush"));
        track.Children.Add(rail);
        track.Children.Add(selection);
        track.Children.Add(startHandle);
        track.Children.Add(endHandle);
        AutomationProperties.SetName(startHandle, UiStrings.Get("UiAudioClipStart"));
        AutomationProperties.SetName(endHandle, UiStrings.Get("UiAudioClipEnd"));
        ToolTip.SetTip(startHandle, UiStrings.Get("UiAudioClipStart"));
        ToolTip.SetTip(endHandle, UiStrings.Get("UiAudioClipEnd"));
        track.SizeChanged += (_, _) => Layout();
        track.PointerPressed += OnPointerPressed;
        track.PointerMoved += OnPointerMoved;
        track.PointerReleased += (_, _) => dragging = null;

        var scale = new Grid { ColumnDefinitions = new("Auto,*,Auto") };
        scale.Children.Add(Caption(Format(viewStart)));
        var right = Caption(Format(viewEnd));
        Grid.SetColumn(right, 2);
        scale.Children.Add(right);

        var fields = new Grid { ColumnDefinitions = new("*,*"), ColumnSpacing = 16 };
        fields.Children.Add(Field("UiSubtitleStart", startText, isStart: true));
        var endField = Field("UiSubtitleEnd", endText, isStart: false);
        Grid.SetColumn(endField, 1);
        fields.Children.Add(endField);

        Children.Add(track);
        Children.Add(scale);
        Children.Add(fields);
        UpdateTexts();
    }

    /// <summary>Moves both handles, e.g. after a reset.</summary>
    internal void SetRange(long start, long end)
    {
        startMs = Math.Clamp(start, viewStart, viewEnd - 1);
        endMs = Math.Clamp(end, startMs + 1, viewEnd);
        Changed();
    }

    private static Border Handle() => new()
    {
        Width = HandleWidth, Height = 22, CornerRadius = new CornerRadius(4), BorderThickness = new Thickness(2),
        Cursor = new Cursor(StandardCursorType.SizeWestEast),
    };

    private static TextBlock TimeText() => new()
    {
        Classes = { "mono" },
        VerticalAlignment = VerticalAlignment.Center,
        MinWidth = 96, TextAlignment = TextAlignment.Center,
    };

    private static TextBlock Caption(string text) => new()
    {
        Text = text, Classes = { "cardHint", "mono" },
    };

    private Control Field(string labelKey, TextBlock value, bool isStart)
    {
        var earlier = NudgeButton("IconPrevious", "UiAudioRangeNudgeEarlier", () => Nudge(isStart, -NudgeMs));
        var later = NudgeButton("IconNext", "UiAudioRangeNudgeLater", () => Nudge(isStart, NudgeMs));
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 2 };
        row.Children.Add(earlier);
        row.Children.Add(value);
        row.Children.Add(later);
        var label = new TextBlock { Text = UiStrings.Get(labelKey), Classes = { "sectionLabel" } };
        return new StackPanel { Spacing = 2, Children = { label, row } };
    }

    private Button NudgeButton(string icon, string tipKey, Action action)
    {
        var tip = UiStrings.Get(tipKey);
        var button = new Button
        {
            Classes = { "toolIcon" },
            Content = new PathIcon { Width = 10, Height = 10, Data = (Geometry?)Avalonia.Application.Current?.FindResource(icon) },
        };
        AutomationProperties.SetName(button, tip);
        ToolTip.SetTip(button, tip);
        button.Click += (_, _) => action();
        return button;
    }

    private void Nudge(bool isStart, long delta)
    {
        if (isStart) startMs = Math.Clamp(startMs + delta, viewStart, endMs - 1);
        else endMs = Math.Clamp(endMs + delta, startMs + 1, viewEnd);
        Changed();
    }

    private void OnPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        var time = TimeAt(e.GetPosition(track).X);
        dragging = Math.Abs(time - startMs) <= Math.Abs(time - endMs) ? startHandle : endHandle;
        MoveDragged(time);
        e.Pointer.Capture(track);
    }

    private void OnPointerMoved(object? sender, PointerEventArgs e)
    {
        if (dragging is not null && e.GetCurrentPoint(track).Properties.IsLeftButtonPressed)
            MoveDragged(TimeAt(e.GetPosition(track).X));
    }

    private void MoveDragged(long time)
    {
        if (dragging == startHandle) startMs = Math.Clamp(time, viewStart, endMs - 1);
        else endMs = Math.Clamp(time, startMs + 1, viewEnd);
        Changed();
    }

    private long TimeAt(double x)
    {
        var usable = Math.Max(1, track.Bounds.Width - HandleWidth);
        var ratio = Math.Clamp((x - HandleWidth / 2) / usable, 0, 1);
        return viewStart + (long)Math.Round(ratio * (viewEnd - viewStart));
    }

    private double XAt(long time)
    {
        var usable = Math.Max(1, track.Bounds.Width - HandleWidth);
        return HandleWidth / 2 + usable * (time - viewStart) / (double)(viewEnd - viewStart);
    }

    private void Changed()
    {
        Layout();
        UpdateTexts();
        RangeChanged?.Invoke(this, EventArgs.Empty);
    }

    private void Layout()
    {
        var width = track.Bounds.Width;
        if (width <= 0) return;
        var middle = track.Bounds.Height / 2;
        rail.Width = Math.Max(0, width - HandleWidth);
        Canvas.SetLeft(rail, HandleWidth / 2);
        Canvas.SetTop(rail, middle - rail.Height / 2);
        var left = XAt(startMs);
        var right = XAt(endMs);
        selection.Width = Math.Max(0, right - left);
        Canvas.SetLeft(selection, left);
        Canvas.SetTop(selection, middle - selection.Height / 2);
        Canvas.SetLeft(startHandle, left - HandleWidth / 2);
        Canvas.SetTop(startHandle, middle - startHandle.Height / 2);
        Canvas.SetLeft(endHandle, right - HandleWidth / 2);
        Canvas.SetTop(endHandle, middle - endHandle.Height / 2);
    }

    private void UpdateTexts()
    {
        startText.Text = Format(startMs);
        endText.Text = Format(endMs);
    }

    internal static string Format(long ms)
    {
        var time = TimeSpan.FromMilliseconds(ms);
        return time.TotalHours >= 1 ? time.ToString(@"h\:mm\:ss\.fff") : time.ToString(@"mm\:ss\.fff");
    }
}
