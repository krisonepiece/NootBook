using System.Globalization;
using Avalonia.Controls;
using Avalonia.Input;

namespace NootBook.Desktop.Views;

internal sealed class SubtitleTextBlock : SelectableTextBlock
{
    private IPointer? selectionPointer;

    public event EventHandler? SelectionCompleted;
    internal bool KeepSelection { get; set; }
    internal bool IsSelectingWithPointer => selectionPointer is not null;

    protected override Type StyleKeyOverride => typeof(SelectableTextBlock);

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        if (e.GetCurrentPoint(this).Properties.PointerUpdateKind == PointerUpdateKind.LeftButtonPressed)
        {
            selectionPointer = e.Pointer;
            Focus(NavigationMethod.Pointer);
        }
        base.OnPointerPressed(e);
    }

    protected override void OnLostFocus(FocusChangedEventArgs e)
    {
        var start = SelectionStart;
        var end = SelectionEnd;
        base.OnLostFocus(e);
        if (KeepSelection)
        {
            SelectionStart = start;
            SelectionEnd = end;
        }
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        var completed = ReferenceEquals(selectionPointer, e.Pointer) && e.Pointer.Captured == this &&
            e.InitialPressMouseButton == MouseButton.Left;
        base.OnPointerReleased(e);
        if (!completed)
            return;
        selectionPointer = null;
        e.Handled = true;
        SelectionCompleted?.Invoke(this, EventArgs.Empty);
    }

    protected override void OnPointerCaptureLost(PointerCaptureLostEventArgs e)
    {
        if (ReferenceEquals(selectionPointer, e.Pointer))
            selectionPointer = null;
        base.OnPointerCaptureLost(e);
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (e.KeyModifiers == KeyModifiers.Shift && e.Key is Key.Left or Key.Right &&
            Text is { Length: > 0 } text)
        {
            var indices = StringInfo.ParseCombiningCharacters(text);
            SelectionEnd = e.Key == Key.Left
                ? Array.FindLast(indices, index => index < SelectionEnd)
                : indices.FirstOrDefault(index => index > SelectionEnd, text.Length);
            e.Handled = true;
            return;
        }

        base.OnKeyDown(e);
    }
}
