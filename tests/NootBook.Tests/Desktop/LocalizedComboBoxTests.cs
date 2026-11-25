using Avalonia.Controls;
using NootBook.Desktop.Views;

namespace NootBook.Tests.Desktop;

public sealed class LocalizedComboBoxTests
{
    [Fact]
    public void SelectedLabel_FollowsLanguageChange()
    {
        var recent = new ComboBoxItem { Content = "最近開啟" };
        var box = new LocalizedComboBox();
        box.Items.Add(recent);
        box.Items.Add(new ComboBoxItem { Content = "書名" });
        box.SelectedIndex = 0;
        Assert.Equal("最近開啟", box.SelectionBoxItem);

        recent.Content = "Recently opened";

        Assert.Equal("Recently opened", box.SelectionBoxItem);
    }
}
