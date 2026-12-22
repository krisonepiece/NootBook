using System.Globalization;
using NootBook.Application.Learning;
using NootBook.Desktop.ViewModels;
using NootBook.Desktop.Views;
using NootBook.Domain.Dialogues;
using NootBook.Domain.Notebooks;

namespace NootBook.Tests.Desktop;

/// <summary>Screen readers read a list item's <c>ToString</c> or bound name, so it must be the text on the row.</summary>
public sealed class ListItemNameTests
{
    [Theory]
    [InlineData("加快速度", "Speed it up · 加快速度")]
    [InlineData("", "Speed it up")]
    public void SavedCards_AreNamedByTextAndMeaning(string meaning, string expected)
    {
        var card = new PinCard(Guid.NewGuid(), "Speed it up") { Meaning = meaning };
        Assert.Equal(expected, NotebookView.SavedCardName.Convert(card, typeof(string), null, CultureInfo.InvariantCulture));

        var pin = new PinRow(new StudyResult(new StudyCardEntry("", Guid.NewGuid(), "Book", "Book", card.Id,
            card.Text, meaning, null, null, null, "", 1)));
        Assert.Equal(expected, pin.ToString());
    }

    [Fact]
    public void Subtitles_AreNamedByOriginalAndTranslation()
    {
        var line = new Dialogue(Guid.NewGuid(), TimeSpan.Zero, TimeSpan.FromSeconds(1), "Speed it up.", "快一點。");
        Assert.Equal("Speed it up. · 快一點。", new DialogueItemViewModel(line, 1).ToString());
    }
}
