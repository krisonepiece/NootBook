using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using NootBook.Application.Learning;
using NootBook.Desktop.ViewModels;

namespace NootBook.Desktop.Views;

/// <summary>Review card whose steps (listen, reveal, rate) each have one main action and a key.</summary>
public partial class ReviewView : UserControl
{
    private readonly StepFocus focus;
    private StudyLibraryViewModel? watched;

    /// <summary>Creates the responsive review surface.</summary>
    public ReviewView()
    {
        InitializeComponent();
        focus = new StepFocus(this, FocusStep);
        SizeChanged += (_, _) => UpdateRatingColumns();
        AddHandler(KeyDownEvent, OnShortcut, RoutingStrategies.Tunnel);
        DataContextChanged += (_, _) =>
        {
            if (watched is not null) watched.PropertyChanged -= OnModelChanged;
            watched = DataContext as StudyLibraryViewModel;
            if (watched is not null) watched.PropertyChanged += OnModelChanged;
        };
    }

    private void UpdateRatingColumns()
    {
        var columns = Bounds.Width < 600 ? 2 : 4;
        RatingsGrid.ColumnDefinitions = new ColumnDefinitions(columns == 2 ? "*,*" : "*,*,*,*");
        var buttons = RatingsGrid.Children.OfType<Button>().ToArray();
        for (var i = 0; i < buttons.Length; i++)
        {
            Grid.SetRow(buttons[i], i / columns);
            Grid.SetColumn(buttons[i], i % columns);
        }
    }

    // Focus follows the step, so Space and the number keys act on what is on screen.
    private void OnModelChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(StudyLibraryViewModel.AnswerShown) or nameof(StudyLibraryViewModel.ReviewCard)
            or nameof(StudyLibraryViewModel.ReviewHeard))
            focus.MoveToStep();
        else if (e.PropertyName == nameof(StudyLibraryViewModel.IsBusy) && watched is { IsBusy: false })
            focus.Restore();
    }

    private bool FocusStep()
    {
        if (watched is null) return true;
        if (watched.ShowReviewRatings)
            return RatingsGrid.Children.OfType<Button>().ElementAtOrDefault(2)?.Focus() == true;
        // Once the line was heard, revealing is the next step, so Space no longer replays it.
        if (watched.IsReviewListeningStep && !watched.ReviewHeard)
            return ListenButton.Focus();
        return !watched.ShowReviewReveal || RevealButton.Focus();
    }

    private async void OnShortcut(object? sender, KeyEventArgs e)
    {
        if (DataContext is not StudyLibraryViewModel { HasReviewCard: true, IsBusy: false } model || e.KeyModifiers != KeyModifiers.None ||
            e.Source is TextBox)
            return;
        if (e.Key == Key.Space && model.ShowReviewReveal && e.Source is not ListBoxItem &&
            (e.Source is not Button button || ReferenceEquals(button, RevealButton)))
        {
            e.Handled = true;
            model.RevealAnswerCommand.Execute(null);
            return;
        }
        if (!model.CanRate)
            return;
        // Physical keys, because an active IME reports these presses as ImeProcessed.
        ReviewRating? rating = e.PhysicalKey switch
        {
            PhysicalKey.Digit1 or PhysicalKey.NumPad1 => ReviewRating.Again,
            PhysicalKey.Digit2 or PhysicalKey.NumPad2 => ReviewRating.Hard,
            PhysicalKey.Digit3 or PhysicalKey.NumPad3 => ReviewRating.Good,
            PhysicalKey.Digit4 or PhysicalKey.NumPad4 => ReviewRating.Easy,
            _ => null,
        };
        if (rating is null)
            return;
        e.Handled = true;
        await model.RateAsync(rating.Value);
    }

    private async void OnPlayOriginal(object? sender, RoutedEventArgs e)
    {
        if (DataContext is not StudyLibraryViewModel study || sender is not Button { Tag: StudyResult card } ||
            TopLevel.GetTopLevel(this) is not Window owner)
            return;
        if (StudyLibraryViewModel.NeedsMediaCut(card) && !await MediaRuntimeView.EnsureAudioExtractionAsync(owner))
            return;
        await study.PlayReviewCommand.ExecuteAsync(null);
    }

    private async void OnRate(object? sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: string value } && Enum.TryParse<ReviewRating>(value, out var rating) &&
            DataContext is StudyLibraryViewModel { CanRate: true } model)
            await model.RateAsync(rating);
    }
}
