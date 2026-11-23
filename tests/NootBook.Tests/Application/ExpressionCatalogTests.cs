using NootBook.Application.Analysis;
using NootBook.Application.Common;
using NootBook.Application.Notebooks.Expressions;
using NootBook.Application.Persistence;
using NootBook.Domain.Dialogues;
using NootBook.Domain.Notebooks;

namespace NootBook.Tests.Application;

public sealed class ExpressionCatalogTests
{
    [Fact]
    public void Collect_IgnoresResultsWithoutBatchRecord()
    {
        var notebook = Sample();
        var result = new DialogueAnalysisResult(notebook.Dialogues[0].Id, new("Sentence draft", ["went out"]));
        var state = new WorkState { Analyses = { ["unrecorded"] = [result] } };

        Assert.Empty(ExpressionCatalog.Collect(notebook, state));
    }

    [Fact]
    public void Collect_KnownOldSource_IsFlaggedEvenIfQuoteStillOccurs()
    {
        var notebook = Sample();
        var dialogue = notebook.Dialogues[0];
        var state = new WorkState
        {
            Analyses = { ["old"] = [new(dialogue.Id, new("Old draft", ["went out"]))] },
            AnalysisBatches = { ["old"] = new("gemini:synthetic", new() { [dialogue.Id] = Sha256.OfText("They went out last year.") }) },
        };

        var candidate = Assert.Single(ExpressionCatalog.Collect(notebook, state));

        Assert.Equal(ExpressionOrigin.Provider, candidate.Origin);
        Assert.Equal("gemini:synthetic", candidate.Provider);
        Assert.True(candidate.SourceChanged);
        Assert.True(candidate.MatchesSource);
    }

    [Fact]
    public void Collect_ExplicitMockOrIdenticalLegacyMock_IsNotPresentedAsAi()
    {
        var notebook = Sample() with { AnalysisProvider = "mock-v1:prompt-v1" };
        var dialogue = notebook.Dialogues[0];
        notebook = notebook.UpdateDialogue(dialogue.WithAnalysis(new("Mock explanation", ["went out"])));
        var state = new WorkState
        {
            Analyses = { ["mock"] = [new(dialogue.Id, new("Mock explanation", ["went out"]))] },
        };
        Assert.Empty(ExpressionCatalog.Collect(notebook, state));
        state.AnalysisBatches["mock"] = new("mock-v1:prompt-v1", new() { [dialogue.Id] = Sha256.OfText(dialogue.OriginalText) });
        Assert.Empty(ExpressionCatalog.Collect(notebook, state));
    }

    private static Notebook Sample() => new(Guid.NewGuid(), "Fixture", "en", "zh-Hant",
        [new Dialogue(Guid.NewGuid(), TimeSpan.Zero, TimeSpan.FromSeconds(2), "We went out yesterday.", null)], DateTimeOffset.UtcNow);
}
