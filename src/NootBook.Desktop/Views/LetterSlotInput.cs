using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Data;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using NootBook.Application.Learning;

namespace NootBook.Desktop.Views;

/// <summary>
/// Answer input drawn as one underline per letter, grouped by word. A transparent text box over the slots
/// takes the typing, so input methods, paste and Backspace behave as in any text field.
/// </summary>
public sealed class LetterSlotInput : UserControl
{
    /// <summary>The answer whose shape is drawn; never shown itself.</summary>
    public static readonly StyledProperty<string?> AnswerProperty =
        AvaloniaProperty.Register<LetterSlotInput, string?>(nameof(Answer));

    /// <summary>The composed response, with skipped words left out.</summary>
    public static readonly StyledProperty<string> TextProperty =
        AvaloniaProperty.Register<LetterSlotInput, string>(nameof(Text), "", defaultBindingMode: BindingMode.TwoWay);

    private readonly TextBox input = new()
    {
        Opacity = 0, AcceptsReturn = false, MaxLength = LetterSlots.MaxSlots * 2, Cursor = new Cursor(StandardCursorType.Ibeam),
        HorizontalAlignment = HorizontalAlignment.Stretch, VerticalAlignment = VerticalAlignment.Stretch,
    };
    private readonly WrapPanel words = new() { ItemSpacing = 18, LineSpacing = 12, IsHitTestVisible = false };
    private bool syncing;

    /// <inheritdoc cref="AnswerProperty"/>
    public string? Answer { get => GetValue(AnswerProperty); set => SetValue(AnswerProperty, value); }

    /// <inheritdoc cref="TextProperty"/>
    public string Text { get => GetValue(TextProperty); set => SetValue(TextProperty, value); }

    /// <summary>Enter was pressed to check the answer.</summary>
    public event EventHandler? Submitted;

    /// <summary>Creates the slot surface.</summary>
    public LetterSlotInput()
    {
        Content = new Panel { Children = { new Border { Padding = new Thickness(4, 8), Child = words }, input } };
        input.TextChanged += (_, _) => OnTyped();
        input.GotFocus += (_, _) => Render();
        input.LostFocus += (_, _) => Render();
        input.KeyDown += (_, e) =>
        {
            if (e.PhysicalKey is PhysicalKey.Enter or PhysicalKey.NumPadEnter && e.KeyModifiers == KeyModifiers.None)
            {
                e.Handled = true;
                Submitted?.Invoke(this, EventArgs.Empty);
            }
        };
    }

    /// <summary>Puts the cursor in the slots.</summary>
    public bool FocusInput() => input.Focus();

    /// <inheritdoc />
    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == AnswerProperty)
            Render();
        else if (change.Property == TextProperty && !syncing && input.Text != Text)
        {
            // A restored or cleared response comes from the model; re-typing it lays it out the same way.
            syncing = true;
            input.Text = Text;
            input.CaretIndex = Text.Length;
            syncing = false;
            Render();
        }
        else if (change.Property == AutomationProperties.NameProperty)
            AutomationProperties.SetName(input, AutomationProperties.GetName(this));
    }

    private void OnTyped()
    {
        if (syncing || Answer is null)
            return;
        syncing = true;
        Text = LetterSlots.Compose(LetterSlots.Fill(Answer, input.Text));
        syncing = false;
        Render();
    }

    private void Render()
    {
        words.Children.Clear();
        if (Answer is null)
            return;
        var layout = LetterSlots.Fill(Answer, input.Text);
        var next = input.IsFocused ? LetterSlots.Next(Answer, input.Text) : null;
        for (var w = 0; w < layout.Count; w++)
        {
            var word = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
            for (var i = 0; i < layout[w].Count; i++)
            {
                var slot = layout[w][i];
                if (!slot.IsSlot)
                {
                    word.Children.Add(new TextBlock { Text = slot.Expected.ToString(), FontSize = 22, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(0, 0, 0, 4) });
                    continue;
                }
                var current = next is { } n && n.Word == w && n.Index == i;
                var cell = new Border
                {
                    Width = 20, Height = 36, BorderThickness = new Thickness(0, 0, 0, current ? 3 : 2),
                    Child = new TextBlock
                    {
                        Text = slot.Typed?.ToString() ?? "", FontSize = 22, FontWeight = FontWeight.SemiBold,
                        HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Bottom,
                        Margin = new Thickness(0, 0, 0, 2),
                    },
                };
                cell.Bind(Border.BorderBrushProperty, cell.GetResourceObservable(current ? "AccentButtonBackground" : "SecondaryTextBrush"));
                word.Children.Add(cell);
            }
            words.Children.Add(word);
        }
    }
}
