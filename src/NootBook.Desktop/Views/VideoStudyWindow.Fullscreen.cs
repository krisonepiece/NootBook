using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;

namespace NootBook.Desktop.Views;

internal partial class VideoStudyWindow
{
    private WindowState windowedState = WindowState.Normal;

    private void OnToggleFullscreen(object? sender, RoutedEventArgs e) => ToggleFullscreen();

    private void ToggleFullscreen()
    {
        if (WindowState == WindowState.FullScreen)
        {
            var restoreFocus = FocusManager?.GetFocusedElement() == ExitFullscreen;
            WindowState = windowedState;
            if (restoreFocus && !EnterFullscreen.Focus())
                MoreButton.Focus();
        }
        else if (player is not null && PlaybackControls.IsEnabled)
        {
            windowedState = WindowState;
            var focus = FocusManager?.GetFocusedElement() as Control;
            WindowState = WindowState.FullScreen;
            if (focus is null || !focus.IsEffectivelyVisible)
                ExitFullscreen.Focus();
        }
    }

    private void OnStudyWindowPropertyChanged(object? sender, AvaloniaPropertyChangedEventArgs e)
    {
        if (e.Property == WindowStateProperty)
        {
            Classes.Set("videoFullscreen", WindowState == WindowState.FullScreen);
            UpdateStudyColumns();
        }
    }

    private bool HandleFullscreenShortcut(KeyEventArgs e)
    {
        if (e.KeyModifiers != KeyModifiers.None)
            return false;

        if (e.Key == Key.F11 || (e.Key == Key.Escape && WindowState == WindowState.FullScreen))
        {
            ToggleFullscreen();
            e.Handled = true;
            return true;
        }
        return false;
    }
}
