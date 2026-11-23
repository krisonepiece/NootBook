using Avalonia;
using Avalonia.Controls;
using Avalonia.Media.Imaging;

namespace NootBook.Desktop.Views;

/// <summary>Bounded shelf thumbnail with a fallback for unavailable images.</summary>
public partial class NotebookCover : UserControl
{
    /// <summary>Local image path.</summary>
    public static readonly StyledProperty<string?> PathProperty =
        AvaloniaProperty.Register<NotebookCover, string?>(nameof(Path));
    private Bitmap? bitmap;

    /// <summary>Local image path.</summary>
    public string? Path { get => GetValue(PathProperty); set => SetValue(PathProperty, value); }

    /// <summary>Creates a cover.</summary>
    public NotebookCover() => InitializeComponent();

    /// <inheritdoc />
    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == PathProperty)
            LoadCover();
    }

    /// <inheritdoc />
    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        LoadCover();
    }

    /// <inheritdoc />
    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        CoverImage.Source = null;
        bitmap?.Dispose();
        bitmap = null;
    }

    private void LoadCover()
    {
        CoverImage.Source = null;
        bitmap?.Dispose();
        bitmap = null;
        if (Path is { Length: > 0 } path)
        {
            try
            {
                using var stream = System.IO.File.OpenRead(path);
                bitmap = Bitmap.DecodeToWidth(stream, 576);
            }
            catch (Exception exception) when (exception is not OutOfMemoryException) { }
        }
        CoverImage.Source = bitmap;
        Fallback.IsVisible = bitmap is null;
    }
}
