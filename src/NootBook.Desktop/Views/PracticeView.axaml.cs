using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using NootBook.Desktop.ViewModels;

namespace NootBook.Desktop.Views;

/// <summary>Focused practice form with a stable progress header and action footer.</summary>
public partial class PracticeView : UserControl
{
    /// <summary>Creates the practice surface using native Fluent controls.</summary>
    public PracticeView()
    {
        InitializeComponent();
        focus = new StepFocus(this, FocusStep);
        // Tunnel so shortcuts are seen before the answer box consumes Ctrl+Enter as a new line.
        AddHandler(KeyDownEvent, OnShortcut, RoutingStrategies.Tunnel, handledEventsToo: true);
        DataContextChanged += (_, _) =>
        {
            if (watched is not null) watched.PropertyChanged -= OnModelChanged;
            watched = DataContext as StudyLibraryViewModel;
            if (watched is not null) watched.PropertyChanged += OnModelChanged;
        };
    }

    private readonly StepFocus focus;
    private StudyLibraryViewModel? watched;

    private void OnModelChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        // The next question is set while the previous answer is still marked as shown, so what to focus is only decided
        // once both have settled.
        if (e.PropertyName is nameof(StudyLibraryViewModel.Session) or nameof(StudyLibraryViewModel.PracticeAnswerShown))
            focus.MoveToStep();
        else if (e.PropertyName == nameof(StudyLibraryViewModel.IsBusy) && watched is { IsBusy: false })
            focus.Restore();
    }

    // The answer box disappears on reveal, so focus moves to the ratings and the 1/2/3 keys keep working;
    // each new question puts the cursor back in the answer box. Quick flips only have their footer button.
    private bool FocusStep()
    {
        if (watched is not { Session: not null } study) return true;
        if (study.ShowPracticeInput)
            return study.UseLetterSlots ? ResponseSlots.FocusInput() : ResponseBox.Focus();
        if (!study.PracticeAnswerShown) return RevealButton.Focus();
        return study.ActiveAnswering
            ? Ratings.Children.OfType<Button>().FirstOrDefault(button => button.IsEffectivelyEnabled)?.Focus() == true
            : NextButton.Focus();
    }

    private async void OnShortcut(object? sender, KeyEventArgs e)
    {
        if (DataContext is not StudyLibraryViewModel { Session: not null, IsBusy: false } study)
            return;
        // Physical keys, because an active Chinese or Japanese IME reports these presses as ImeProcessed.
        if (e.PhysicalKey is PhysicalKey.Enter or PhysicalKey.NumPadEnter && e.KeyModifiers == KeyModifiers.Control && !study.PracticeAnswerShown)
        {
            e.Handled = true;
            await study.RevealPracticeAnswerCommand.ExecuteAsync(null);
            return;
        }
        // Digits rate only once the answer is shown, when the answer box is no longer on screen.
        if (!study.PracticeAnswerShown || !study.ActiveAnswering || e.KeyModifiers != KeyModifiers.None)
            return;
        var rating = e.PhysicalKey switch
        {
            PhysicalKey.Digit1 or PhysicalKey.NumPad1 when study.CanAssessIndependently => "Independent",
            PhysicalKey.Digit2 or PhysicalKey.NumPad2 => "WithHelp",
            PhysicalKey.Digit3 or PhysicalKey.NumPad3 => "NotYet",
            _ => null,
        };
        if (rating is null)
            return;
        e.Handled = true;
        await study.RatePracticeCommand.ExecuteAsync(rating);
    }

    private async void OnReturnToVideo(object? sender, RoutedEventArgs e)
    {
        if (DataContext is not StudyLibraryViewModel study || sender is not Button button ||
            button.Tag is not StudyResult { HasVideoSource: true } result ||
            TopLevel.GetTopLevel(this) is not MainWindow { DataContext: MainWindowViewModel shell } owner)
            return;
        button.IsEnabled = false;
        try
        {
            if (study.Session is not null)
                await study.SavePracticeDraftCommand.ExecuteAsync(null);
            await shell.OpenPracticeVideoAsync(result.Entry, (editor, source, dialogue) =>
                VideoStudyWindow.ShowForNotebookAsync(owner, editor, source, dialogue));
        }
        finally { button.IsEnabled = true; }
    }

    private async void OnPlayOriginal(object? sender, RoutedEventArgs e)
    {
        if (DataContext is StudyLibraryViewModel study && await CanPlayAsync(sender))
            await study.PlayPracticeCommand.ExecuteAsync(null);
    }

    private async void OnPlaySlowly(object? sender, RoutedEventArgs e)
    {
        // Slowing a clip always needs FFmpeg, even when the clip itself is saved.
        if (DataContext is StudyLibraryViewModel study && await CanPlayAsync(sender, slow: true))
            await study.PlayPracticeSlowlyCommand.ExecuteAsync(null);
    }

    private async Task<bool> CanPlayAsync(object? sender, bool slow = false)
    {
        if (sender is not Button { Tag: StudyResult card } || TopLevel.GetTopLevel(this) is not Window owner)
            return false;
        // Cards without a saved clip are cut from the linked video, which needs FFmpeg the first time.
        return !(slow || StudyLibraryViewModel.NeedsMediaCut(card)) || await MediaRuntimeView.EnsureAudioExtractionAsync(owner);
    }

    private async void OnSlotsSubmitted(object? sender, EventArgs e)
    {
        if (DataContext is StudyLibraryViewModel { Session: not null, IsBusy: false, PracticeAnswerShown: false } model)
            await model.RevealPracticeAnswerCommand.ExecuteAsync(null);
    }

    private async void OnResponseLostFocus(object? sender, RoutedEventArgs e)
    {
        // Saving disables the buttons; let the one being tabbed to take the focus first, so it can be given back.
        await Avalonia.Threading.Dispatcher.UIThread.InvokeAsync(() => { }, Avalonia.Threading.DispatcherPriority.Background);
        if (DataContext is StudyLibraryViewModel { Session: not null, IsBusy: false } model)
            await model.SavePracticeDraftCommand.ExecuteAsync(null);
    }
}
