using NootBook.Application.Analysis;

namespace NootBook.Tests.Application;

public sealed class AnalysisResultValidatorTests
{
    [Theory]
    [InlineData("missing", "1 missing")]
    [InlineData("duplicate", "1 duplicate")]
    [InlineData("unknown", "1 unknown IDs")]
    [InlineData("null", "1 empty results")]
    public void Validate_InvalidIdentity_ReportsCountsWithoutEchoingContent(string scenario, string detail)
    {
        Guid[] ids = [Guid.NewGuid(), Guid.NewGuid()];
        var first = new DialogueAnalysisResult(ids[0], new("private-subtitle", []));
        DialogueAnalysisResult[] results = scenario switch
        {
            "missing" => [first],
            "duplicate" => [first, first],
            "unknown" => [first, new(Guid.NewGuid(), new("private-subtitle", []))],
            _ => [first, null!],
        };

        var error = Assert.Throws<InvalidDataException>(() => AnalysisResultValidator.Validate(ids, results));

        Assert.Contains("expected 2 results", error.Message);
        Assert.Contains(detail, error.Message);
        Assert.DoesNotContain("private-subtitle", error.ToString());
        Assert.DoesNotContain(ids[0].ToString(), error.Message);
    }

    [Theory]
    [InlineData("explanation", "explanation")]
    [InlineData("expressions", "expressions")]
    [InlineData("empty-phrase", "blank entry")]
    [InlineData("long-explanation", "64,000")]
    [InlineData("long-phrase", "4,000")]
    public void Validate_InvalidField_ReportsOriginalItemPositionAndField(string scenario, string detail)
    {
        Guid[] ids = [Guid.NewGuid(), Guid.NewGuid()];
        var invalid = new DialogueAnalysisResult(ids[1], scenario switch
        {
            "explanation" => new(" ", []),
            "expressions" => new("private-subtitle", null!),
            "long-explanation" => new(new string('x', 64_001), []),
            "long-phrase" => new("private-subtitle", [new string('x', 4001)]),
            _ => new("private-subtitle", [" "]),
        });
        DialogueAnalysisResult[] results = [invalid, new(ids[0], new("private-subtitle", []))];

        var error = Assert.Throws<InvalidDataException>(() => AnalysisResultValidator.Validate(ids, results));

        Assert.Contains("AI result 2", error.Message);
        Assert.Contains(detail, error.Message);
        Assert.DoesNotContain("private-subtitle", error.ToString());
    }

    [Fact]
    public void Validate_ValidResultsInDifferentOrderWithNoExpressions_Accepts()
    {
        Guid[] ids = [Guid.NewGuid(), Guid.NewGuid()];
        DialogueAnalysisResult[] results = [new(ids[1], new("Noise label", [])), new(ids[0], new("Credit", []))];

        AnalysisResultValidator.Validate(ids, results);
    }
}
