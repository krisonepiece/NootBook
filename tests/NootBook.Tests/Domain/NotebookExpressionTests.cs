using NootBook.Domain.Dialogues;
using NootBook.Domain.Expressions;
using NootBook.Domain.Notebooks;

namespace NootBook.Tests.Domain;

public sealed class NotebookExpressionTests
{
    [Fact]
    public void SaveExpression_RequiresVerbatimQuoteButAllowsDictionaryForm()
    {
        var notebook = Sample();
        var source = notebook.Dialogues[0];
        Assert.Throws<InvalidDataException>(() => notebook.SaveExpression(null, source.Id, "go out", null, null));

        var saved = notebook.SaveExpression(null, source.Id, "went out", "go out", "外出");

        var expression = Assert.Single(saved.Expressions);
        Assert.Equal("went out", expression.Quote);
        Assert.Equal("go out", expression.DictionaryForm);
        Assert.Equal(source.OriginalText, expression.SourceText);
        Assert.Throws<InvalidDataException>(() => saved.SaveExpression(null, source.Id, "went out", "different", null));
        var edited = saved.SaveExpression(expression.Id, source.Id, "went out", "go out", "修訂");
        Assert.Equal(expression.Id, Assert.Single(edited.Expressions).Id);
        Assert.Equal("修訂", edited.Expressions[0].Meaning);
    }

    [Fact]
    public void EditingOrRemovingSource_PreservesAdoptedSnapshot()
    {
        var notebook = Sample();
        var source = notebook.Dialogues[0];
        notebook = notebook.SaveExpression(null, source.Id, "went out", null, null);
        var changed = notebook.UpdateDialogue(source.Edit(source.Start, source.End, "We stayed home.", null));

        Assert.Equal("We went out yesterday.", Assert.Single(changed.Expressions).SourceText);
        var removed = changed.RemoveDialogue(source.Id);
        Assert.Empty(removed.Dialogues);
        Assert.Equal(notebook.Expressions[0], Assert.Single(removed.Expressions));
        Assert.Throws<KeyNotFoundException>(() => removed.SaveExpression(removed.Expressions[0].Id, source.Id, "went out", null, null));
    }

    [Fact]
    public void RemoveExpression_PersistentlyDismissesQuoteWithoutEditingAiDraft()
    {
        var notebook = Sample();
        var source = notebook.Dialogues[0];
        notebook = notebook.SaveExpression(null, source.Id, "went out", null, null);

        var removed = notebook.RemoveExpression(notebook.Expressions[0].Id);

        Assert.Empty(removed.Expressions);
        Assert.Contains(new ExpressionCandidateKey(source.Id, "went out"), removed.DismissedExpressions);
        Assert.Same(source.Analysis, removed.Dialogues[0].Analysis);
    }

    private static Notebook Sample() => new(Guid.NewGuid(), "Expressions", "en", "zh-Hant",
        [new Dialogue(Guid.NewGuid(), TimeSpan.Zero, TimeSpan.FromSeconds(2), "We went out yesterday.", null)
            .WithAnalysis(new("Sentence explanation", ["went out"]))], DateTimeOffset.UtcNow);
}
