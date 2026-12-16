using Avalonia;
using Avalonia.Controls;

namespace NootBook.Desktop.Views;

/// <summary>
/// One study-card section (design §8): a 96px label column, the content, and optional actions on the right.
/// Children in order: label, content, actions (optional). At ≤900px window width, or when the row itself is narrow,
/// the label moves above the content (design §5.3).
/// </summary>
public sealed class DocRow : Panel
{
    internal const double LabelWidth = 96;
    private const double Gap = 16;
    private const double StackedRowWidth = 480;
    private TopLevel? topLevel;

    /// <summary>Whether the label sits above the content.</summary>
    public bool IsStacked { get; private set; }

    /// <inheritdoc />
    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        topLevel = TopLevel.GetTopLevel(this);
        if (topLevel is not null)
            topLevel.SizeChanged += OnTopLevelSizeChanged;
    }

    /// <inheritdoc />
    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        if (topLevel is not null)
            topLevel.SizeChanged -= OnTopLevelSizeChanged;
        topLevel = null;
    }

    private void OnTopLevelSizeChanged(object? sender, SizeChangedEventArgs e) => InvalidateMeasure();

    private Control? Child(int index) => Children.Count > index && Children[index].IsVisible ? Children[index] : null;

    /// <inheritdoc />
    protected override Size MeasureOverride(Size availableSize)
    {
        var width = double.IsInfinity(availableSize.Width) ? 720 : availableSize.Width;
        IsStacked = width < StackedRowWidth || (topLevel?.ClientSize.Width ?? double.MaxValue) <= ListDetailPanel.SingleColumnWidth;
        var label = Child(0);
        var content = Child(1);
        var actions = Child(2);
        actions?.Measure(new Size(width, double.PositiveInfinity));
        var actionsWidth = actions is null ? 0 : actions.DesiredSize.Width + Gap;
        var contentWidth = Math.Max(0, width - actionsWidth - (IsStacked ? 0 : LabelWidth + Gap));
        label?.Measure(new Size(IsStacked ? width : LabelWidth, double.PositiveInfinity));
        content?.Measure(new Size(contentWidth, double.PositiveInfinity));
        var labelHeight = label?.DesiredSize.Height ?? 0;
        var body = Math.Max(content?.DesiredSize.Height ?? 0, actions?.DesiredSize.Height ?? 0);
        return new Size(width, IsStacked ? labelHeight + (label is null ? 0 : 6) + body : Math.Max(labelHeight, body));
    }

    /// <inheritdoc />
    protected override Size ArrangeOverride(Size finalSize)
    {
        var label = Child(0);
        var content = Child(1);
        var actions = Child(2);
        var actionsWidth = actions is null ? 0 : actions.DesiredSize.Width;
        var top = 0d;
        var left = 0d;
        if (IsStacked)
        {
            if (label is not null)
            {
                label.Arrange(new Rect(0, 0, finalSize.Width, label.DesiredSize.Height));
                top = label.DesiredSize.Height + 6;
            }
        }
        else
        {
            // Nudge the 13px label down so its baseline lines up with the 16px content.
            label?.Arrange(new Rect(0, 3, LabelWidth, label.DesiredSize.Height));
            left = LabelWidth + Gap;
        }
        var contentWidth = Math.Max(0, finalSize.Width - left - (actions is null ? 0 : actionsWidth + Gap));
        content?.Arrange(new Rect(left, top, contentWidth, content.DesiredSize.Height));
        actions?.Arrange(new Rect(finalSize.Width - actionsWidth, top, actionsWidth, actions.DesiredSize.Height));
        return finalSize;
    }
}
