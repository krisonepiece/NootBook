using Avalonia;
using Avalonia.Controls;
using Avalonia.Data.Converters;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;

namespace NootBook.Desktop.Views;

/// <summary>
/// List + detail layout of design §5.2: the first child is the list column (260–360px), the second the detail.
/// At ≤900px window width it becomes a single column (§5.3): the list shows until an item is opened, then the detail
/// shows with a back button bound to <see cref="IsSingleColumn"/> that calls <see cref="ShowList"/>.
/// </summary>
public sealed class ListDetailPanel : Panel
{
    /// <summary>Window width at or below which list and detail share one column.</summary>
    internal const double SingleColumnWidth = 900;
    private const double MinListWidth = 260;
    private const double MaxListWidth = 360;

    /// <summary>Whether the single-column layout shows the detail instead of the list.</summary>
    public static readonly StyledProperty<bool> ShowDetailProperty =
        AvaloniaProperty.Register<ListDetailPanel, bool>(nameof(ShowDetail));

    /// <summary>Whether list and detail share one column.</summary>
    public static readonly DirectProperty<ListDetailPanel, bool> IsSingleColumnProperty =
        AvaloniaProperty.RegisterDirect<ListDetailPanel, bool>(nameof(IsSingleColumn), panel => panel.IsSingleColumn);

    /// <summary>Detail margins: 32px sides, or 16px in the single-column layout (§5.3).</summary>
    public static IValueConverter DetailMargin { get; } = new FuncValueConverter<bool, Thickness>(single =>
        single ? new Thickness(16, 12, 16, 32) : new Thickness(32, 20, 32, 48));

    /// <summary>Divider right of the list column; none in the single-column layout.</summary>
    public static IValueConverter ListDivider { get; } = new FuncValueConverter<bool, Thickness>(single =>
        single ? default : new Thickness(0, 0, 1, 0));

    private TopLevel? topLevel;
    private bool isSingleColumn;

    static ListDetailPanel() => AffectsMeasure<ListDetailPanel>(ShowDetailProperty);

    /// <summary>Creates the panel.</summary>
    public ListDetailPanel()
    {
        AddHandler(TappedEvent, OnTapped, RoutingStrategies.Bubble, handledEventsToo: true);
        AddHandler(KeyDownEvent, OnKeyDown, RoutingStrategies.Bubble, handledEventsToo: true);
    }

    /// <summary>Whether the single-column layout shows the detail instead of the list.</summary>
    public bool ShowDetail { get => GetValue(ShowDetailProperty); set => SetValue(ShowDetailProperty, value); }

    /// <summary>Whether list and detail share one column.</summary>
    public bool IsSingleColumn { get => isSingleColumn; private set => SetAndRaise(IsSingleColumnProperty, ref isSingleColumn, value); }

    /// <summary>Returns from the detail to the list in the single-column layout.</summary>
    internal static void ShowList(Control from)
    {
        if (from.FindAncestorOfType<ListDetailPanel>() is { } panel)
            panel.ShowDetail = false;
    }

    /// <inheritdoc />
    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        topLevel = TopLevel.GetTopLevel(this);
        if (topLevel is not null)
            topLevel.SizeChanged += OnTopLevelSizeChanged;
        UpdateColumns();
    }

    /// <inheritdoc />
    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        if (topLevel is not null)
            topLevel.SizeChanged -= OnTopLevelSizeChanged;
        topLevel = null;
    }

    private void OnTopLevelSizeChanged(object? sender, SizeChangedEventArgs e) => UpdateColumns();

    private void UpdateColumns()
    {
        IsSingleColumn = topLevel is not null && topLevel.ClientSize.Width <= SingleColumnWidth;
        ApplyVisibility();
        InvalidateMeasure();
    }

    /// <inheritdoc />
    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == ShowDetailProperty)
            ApplyVisibility();
    }

    private void ApplyVisibility()
    {
        var (list, detail) = Parts();
        if (list is not null) list.IsVisible = !IsSingleColumn || !ShowDetail;
        if (detail is not null) detail.IsVisible = !IsSingleColumn || ShowDetail;
    }

    private bool FromListItem(RoutedEventArgs e) => Children.Count > 0 && e.Source is Visual source &&
        source.FindAncestorOfType<ListBoxItem>(includeSelf: true) is { } item &&
        item.FindAncestorOfType<ListBox>()?.Classes.Contains("segmented") != true &&
        Children[0].IsVisualAncestorOf(item);

    private void OnTapped(object? sender, TappedEventArgs e)
    {
        if (IsSingleColumn && FromListItem(e))
            ShowDetail = true;
    }

    private void OnKeyDown(object? sender, KeyEventArgs e)
    {
        if (IsSingleColumn && e.Key == Key.Enter && FromListItem(e))
            ShowDetail = true;
    }

    private (Control? List, Control? Detail) Parts() =>
        (Children.Count > 0 ? Children[0] : null, Children.Count > 1 ? Children[1] : null);

    /// <inheritdoc />
    protected override Size MeasureOverride(Size availableSize)
    {
        var (list, detail) = Parts();
        if (IsSingleColumn)
        {
            var shown = ShowDetail ? detail : list;
            shown?.Measure(availableSize);
            return shown?.DesiredSize ?? default;
        }

        var listWidth = ListWidth(availableSize.Width);
        list?.Measure(availableSize.WithWidth(listWidth));
        detail?.Measure(availableSize.WithWidth(Math.Max(0, availableSize.Width - listWidth)));
        return new Size(double.IsInfinity(availableSize.Width) ? listWidth + (detail?.DesiredSize.Width ?? 0) : availableSize.Width,
            Math.Max(list?.DesiredSize.Height ?? 0, detail?.DesiredSize.Height ?? 0));
    }

    /// <inheritdoc />
    protected override Size ArrangeOverride(Size finalSize)
    {
        var (list, detail) = Parts();
        if (IsSingleColumn)
        {
            (ShowDetail ? detail : list)?.Arrange(new Rect(finalSize));
            return finalSize;
        }

        var listWidth = ListWidth(finalSize.Width);
        list?.Arrange(new Rect(0, 0, listWidth, finalSize.Height));
        detail?.Arrange(new Rect(listWidth, 0, Math.Max(0, finalSize.Width - listWidth), finalSize.Height));
        return finalSize;
    }

    private static double ListWidth(double width) =>
        double.IsInfinity(width) ? MaxListWidth : Math.Clamp(width * 0.36, MinListWidth, MaxListWidth);
}
