using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;

namespace NootBook.Desktop.Views;

/// <summary>
/// Keeps the keyboard on the current step of a question. Buttons are disabled while an answer is saved or audio is
/// prepared, and Avalonia then drops the focus to the window, where the page's shortcuts no longer reach it.
/// </summary>
internal sealed class StepFocus
{
    private readonly Control view;
    private readonly Func<bool> focusStep;
    private Control? last;
    private bool stepChanged;

    /// <summary>Watches a page. <paramref name="focusStep"/> focuses the current step's control, or returns false when it cannot yet.</summary>
    internal StepFocus(Control view, Func<bool> focusStep)
    {
        this.view = view;
        this.focusStep = focusStep;
        view.AddHandler(InputElement.GotFocusEvent, (_, e) => last = e.Source as Control, RoutingStrategies.Bubble, handledEventsToo: true);
    }

    /// <summary>A new step is on screen, so the focus moves to it.</summary>
    internal void MoveToStep()
    {
        stepChanged = true;
        Restore();
    }

    /// <summary>Work has ended: completes a pending move, or gives the focus back if disabling the controls dropped it.</summary>
    internal void Restore() => Dispatcher.UIThread.Post(() =>
    {
        if (!view.IsEffectivelyVisible)
            return;
        if (stepChanged)
            stepChanged = !focusStep();
        else if (last is not null && TopLevel.GetTopLevel(view)?.FocusManager?.GetFocusedElement() is null or TopLevel && !last.Focus())
            focusStep();
    }, DispatcherPriority.Background);
}
