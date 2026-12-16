using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Metadata;

namespace NootBook.Desktop.Views;

/// <summary>
/// One settings row (design §6, settings page): a title and optional 12px description on the left, the control on the
/// right, separated from the row above by a divider. Below 512px (a ≤640px window) the control wraps to its own line.
/// </summary>
public sealed class SettingRow : Border
{
    /// <summary>Row title.</summary>
    public static readonly StyledProperty<string?> TitleProperty = AvaloniaProperty.Register<SettingRow, string?>(nameof(Title));

    /// <summary>Optional help or status under the title; hidden when empty.</summary>
    public static readonly StyledProperty<string?> DescriptionProperty =
        AvaloniaProperty.Register<SettingRow, string?>(nameof(Description));

    /// <summary>Shows the description as an error (danger color).</summary>
    public static readonly StyledProperty<bool> IsErrorProperty = AvaloniaProperty.Register<SettingRow, bool>(nameof(IsError));

    private const double NarrowWidth = 512;
    private readonly Grid grid = new() { ColumnDefinitions = new("*,Auto"), RowDefinitions = new("Auto,Auto"), ColumnSpacing = 16 };
    private readonly TextBlock title = new() { FontWeight = FontWeight.SemiBold, TextWrapping = TextWrapping.Wrap };
    private readonly TextBlock description = new() { FontSize = 12, TextWrapping = TextWrapping.Wrap, IsVisible = false };
    private Control? action;
    private IDisposable? descriptionBrush;

    /// <summary>Creates an empty row.</summary>
    public SettingRow()
    {
        BorderThickness = new Thickness(0, 1, 0, 0);
        Padding = new Thickness(0, 12);
        this.Bind(BorderBrushProperty, this.GetResourceObservable("LineBrush"));
        var text = new StackPanel { Spacing = 2, VerticalAlignment = VerticalAlignment.Center, Children = { title, description } };
        grid.Children.Add(text);
        Child = grid;
        UpdateDescriptionBrush();
        SizeChanged += (_, _) => Arrange();
    }

    /// <inheritdoc cref="TitleProperty" />
    public string? Title { get => GetValue(TitleProperty); set => SetValue(TitleProperty, value); }

    /// <inheritdoc cref="DescriptionProperty" />
    public string? Description { get => GetValue(DescriptionProperty); set => SetValue(DescriptionProperty, value); }

    /// <inheritdoc cref="IsErrorProperty" />
    public bool IsError { get => GetValue(IsErrorProperty); set => SetValue(IsErrorProperty, value); }

    /// <summary>The control shown on the right (or below, when narrow).</summary>
    [Content]
    public Control? Action
    {
        get => action;
        set
        {
            if (action is not null)
                grid.Children.Remove(action);
            action = value;
            if (value is null)
                return;
            value.VerticalAlignment = VerticalAlignment.Center;
            grid.Children.Add(value);
            Arrange();
        }
    }

    /// <inheritdoc />
    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == TitleProperty)
            title.Text = Title;
        else if (change.Property == DescriptionProperty)
        {
            description.Text = Description;
            description.IsVisible = !string.IsNullOrWhiteSpace(Description);
        }
        else if (change.Property == IsErrorProperty)
            UpdateDescriptionBrush();
    }

    private void UpdateDescriptionBrush()
    {
        descriptionBrush?.Dispose();
        descriptionBrush = description.Bind(TextBlock.ForegroundProperty,
            description.GetResourceObservable(IsError ? "DangerBrush" : "SecondaryTextBrush"));
    }

    private void Arrange()
    {
        if (action is null)
            return;
        var narrow = Bounds.Width > 0 && Bounds.Width < NarrowWidth;
        Grid.SetColumn(action, narrow ? 0 : 1);
        Grid.SetRow(action, narrow ? 1 : 0);
        action.HorizontalAlignment = narrow ? HorizontalAlignment.Left : HorizontalAlignment.Right;
        action.Margin = narrow ? new Thickness(0, 8, 0, 0) : default;
    }
}
