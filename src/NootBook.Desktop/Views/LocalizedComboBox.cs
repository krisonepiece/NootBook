using Avalonia;
using Avalonia.Controls;

namespace NootBook.Desktop.Views;

/// <summary>
/// A ComboBox whose closed box follows the selected item's text when the UI language changes.
/// </summary>
/// <remarks>
/// ComboBox copies the selected item's text into its selection box when the selection changes. A
/// <c>{DynamicResource}</c> item label updates after a language switch, but the copy does not, so the box kept
/// showing the old language until the user picked another item.
/// </remarks>
public class LocalizedComboBox : ComboBox
{
    static LocalizedComboBox()
    {
        ContentControl.ContentProperty.Changed.AddClassHandler<ComboBoxItem>((item, _) =>
        {
            if ((ItemsControlFromItemContainer(item) ?? item.Parent) is LocalizedComboBox box && ReferenceEquals(box.SelectedItem, item)
                && item.Content is not Control)
                box.SelectionBoxItem = item.Content;
        });
    }

    /// <inheritdoc />
    protected override Type StyleKeyOverride => typeof(ComboBox);
}
