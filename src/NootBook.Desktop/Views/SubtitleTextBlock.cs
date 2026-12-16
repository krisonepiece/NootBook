using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;

namespace NootBook.Desktop.Views;

internal sealed class SubtitleTextBlock : SelectableTextBlock
{
    /// <summary>Text to mark as a search hit: soft highlight with an underline (design §2.3).</summary>
    public static readonly StyledProperty<string?> HighlightQueryProperty =
        AvaloniaProperty.Register<SubtitleTextBlock, string?>(nameof(HighlightQuery));

    private IPointer? selectionPointer;

    static SubtitleTextBlock() => AffectsRender<SubtitleTextBlock>(HighlightQueryProperty);

    public string? HighlightQuery
    {
        get => GetValue(HighlightQueryProperty);
        set => SetValue(HighlightQueryProperty, value);
    }

    public event EventHandler? SelectionCompleted;
    internal bool KeepSelection { get; set; }
    internal bool IsSelectingWithPointer => selectionPointer is not null;

    protected override Type StyleKeyOverride => typeof(SelectableTextBlock);

    protected override void RenderTextLayout(DrawingContext context, Point origin)
    {
        // Drawn under the text, like the selection highlight of SelectableTextBlock.
        if (HighlightQuery is { Length: > 0 } query && Text is { Length: > 0 } text &&
            this.TryFindResource("HitSoftBrush", ActualThemeVariant, out var soft) && soft is IBrush fill &&
            this.TryFindResource("HitBrush", ActualThemeVariant, out var line) && line is IBrush underline)
        {
            using var offset = context.PushTransform(Matrix.CreateTranslation(origin.X, origin.Y));
            for (var index = text.IndexOf(query, StringComparison.OrdinalIgnoreCase); index >= 0;
                 index = text.IndexOf(query, index + query.Length, StringComparison.OrdinalIgnoreCase))
            {
                foreach (var rect in TextLayout.HitTestTextRange(index, query.Length))
                {
                    context.FillRectangle(fill, rect, 2);
                    context.FillRectangle(underline, new Rect(rect.X, rect.Bottom - 1, rect.Width, 1));
                }
            }
        }
        base.RenderTextLayout(context, origin);
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        if (e.GetCurrentPoint(this).Properties.PointerUpdateKind == PointerUpdateKind.LeftButtonPressed)
        {
            selectionPointer = e.Pointer;
            Focus(NavigationMethod.Pointer);
        }
        base.OnPointerPressed(e);
    }

    protected override void OnLostFocus(FocusChangedEventArgs e)
    {
        var start = SelectionStart;
        var end = SelectionEnd;
        base.OnLostFocus(e);
        if (KeepSelection)
        {
            SelectionStart = start;
            SelectionEnd = end;
        }
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        var completed = ReferenceEquals(selectionPointer, e.Pointer) && e.Pointer.Captured == this &&
            e.InitialPressMouseButton == MouseButton.Left;
        base.OnPointerReleased(e);
        if (!completed)
            return;
        selectionPointer = null;
        e.Handled = true;
        SelectionCompleted?.Invoke(this, EventArgs.Empty);
    }

    protected override void OnPointerCaptureLost(PointerCaptureLostEventArgs e)
    {
        if (ReferenceEquals(selectionPointer, e.Pointer))
            selectionPointer = null;
        base.OnPointerCaptureLost(e);
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (e.KeyModifiers == KeyModifiers.Shift && e.Key is Key.Left or Key.Right &&
            Text is { Length: > 0 } text)
        {
            var indices = StringInfo.ParseCombiningCharacters(text);
            SelectionEnd = e.Key == Key.Left
                ? Array.FindLast(indices, index => index < SelectionEnd)
                : indices.FirstOrDefault(index => index > SelectionEnd, text.Length);
            e.Handled = true;
            return;
        }

        base.OnKeyDown(e);
    }
}
