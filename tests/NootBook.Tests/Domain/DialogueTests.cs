using NootBook.Domain.Common;
using NootBook.Domain.Dialogues;

namespace NootBook.Tests.Domain;

public sealed class DialogueTests
{
    [Fact]
    public void Edit_TimingChanged_DropsAudioKeepsAnalysisAndMarksReviewed()
    {
        var dialogue = new Dialogue(Guid.NewGuid(), TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(2), "Hello", "你好")
            .WithAnalysis(new AnalysisDraft("note", []))
            .WithAudio(new AudioClip("audio/a.opus", "00", 900, 2100, 1200));

        var edited = dialogue.Edit(TimeSpan.FromSeconds(1.2), dialogue.End, "Hello", "你好");

        Assert.Equal(AlignmentStatus.Reviewed, edited.AlignmentStatus);
        Assert.Null(edited.Audio);
        Assert.NotNull(edited.Analysis);
    }

    [Fact]
    public void Edit_EndBeforeStart_Throws()
    {
        var dialogue = new Dialogue(Guid.NewGuid(), TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(2), "Hello", null);

        Assert.Throws<InvalidDataException>(() => dialogue.Edit(dialogue.End, dialogue.Start, "Hello", null));
    }

    [Fact]
    public void Edit_TranslationChanged_ClearsOldTranslationLinks()
    {
        var dialogue = new Dialogue(Guid.NewGuid(), TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(2), "Hello", "你好")
        {
            TranslationCueSequences = [4],
        };

        var edited = dialogue.Edit(dialogue.Start, dialogue.End, dialogue.OriginalText, "人工改寫");

        Assert.Empty(edited.TranslationCueSequences);
        Assert.Equal([4], dialogue.TranslationCueSequences);
    }

    [Theory]
    [InlineData("EN", "en")]
    [InlineData("zh-hant", "zh-Hant")]
    [InlineData("pt-br", "pt-BR")]
    [InlineData("es-419", "es-419")]
    public void Normalize_ValidTag_ReturnsCanonicalCasing(string input, string expected) =>
        Assert.Equal(expected, LanguageTag.Normalize(input));

    [Theory]
    [InlineData("")]
    [InlineData("english")]
    [InlineData("zh_TW")]
    public void Normalize_MalformedTag_Throws(string input) =>
        Assert.Throws<ArgumentException>(() => LanguageTag.Normalize(input));
}
