using Avalonia.Controls;
using Avalonia.Interactivity;
using NootBook.Application.Learning;
using NootBook.Desktop.ViewModels;

namespace NootBook.Desktop.Views;

/// <summary>Review content with a fixed, equally weighted rating bar.</summary>
public partial class ReviewView : UserControl
{
    /// <summary>Creates the responsive review surface.</summary>
    public ReviewView()
    {
        InitializeComponent();
        SizeChanged += (_, _) => UpdateRatingColumns();
    }

    private void UpdateRatingColumns()
    {
        var columns = Bounds.Width < 700 ? 2 : 4;
        RatingsGrid.ColumnDefinitions = new ColumnDefinitions(columns == 2 ? "*,*" : "*,*,*,*");
        var buttons = RatingsGrid.Children.OfType<Button>().ToArray();
        for (var i = 0; i < buttons.Length; i++)
        {
            Grid.SetRow(buttons[i], i / columns);
            Grid.SetColumn(buttons[i], i % columns);
        }
    }

    private async void OnRate(object? sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: string value } && Enum.TryParse<ReviewRating>(value, out var rating) &&
            DataContext is StudyLibraryViewModel { CanRate: true } model)
            await model.RateAsync(rating);
    }
}
