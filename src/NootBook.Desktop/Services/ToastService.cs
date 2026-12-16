using Avalonia.Threading;

namespace NootBook.Desktop.Services;

/// <summary>A short notification shown at the bottom of the main window, optionally with one action (usually 復原).</summary>
/// <param name="text">Message.</param>
/// <param name="actionLabel">Action button text; null for a plain notification.</param>
/// <param name="action">Runs when the action button is clicked; the toast closes first.</param>
public sealed class ToastMessage(string text, string? actionLabel = null, Func<Task>? action = null)
{
    /// <summary>Message.</summary>
    public string Text { get; } = text;

    /// <summary>Action button text.</summary>
    public string? ActionLabel { get; } = action is null ? null : actionLabel;

    /// <summary>Action run by the button.</summary>
    public Func<Task>? Action { get; } = action;

    /// <summary>Whether the toast shows an action button.</summary>
    public bool HasAction => Action is not null;

    /// <summary>How long the toast stays: longer with an action or a long message.</summary>
    internal TimeSpan Duration => TimeSpan.FromMilliseconds(Math.Clamp(Text.Length * 60, HasAction ? 6500 : 4000, 10000));
}

/// <summary>
/// App-wide entry point for toasts. The main window registers its view model as the host; views and view models anywhere
/// can call <see cref="Show"/> or <see cref="ShowUndo"/>.
/// </summary>
internal static class ToastService
{
    /// <summary>Receives toasts; set by the main window.</summary>
    internal static Action<ToastMessage>? Host { get; set; }

    /// <summary>Shows a notification; with <paramref name="action"/>, also an action button.</summary>
    internal static void Show(string text, string? actionLabel = null, Func<Task>? action = null)
    {
        if (string.IsNullOrWhiteSpace(text) || Host is not { } host)
            return;
        var toast = new ToastMessage(text, actionLabel, action);
        if (Dispatcher.UIThread.CheckAccess())
            host(toast);
        else
            Dispatcher.UIThread.Post(() => host(toast));
    }

    /// <summary>Shows a notification with a 復原 (Undo) button.</summary>
    internal static void ShowUndo(string text, Func<Task> undo) => Show(text, UiStrings.Get("UiUndo"), undo);
}
