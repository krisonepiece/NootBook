using NootBook.Application.Analysis;
using NootBook.Infrastructure.Persistence;

namespace NootBook.Tests.Infrastructure;

public sealed class JsonSubtitleExplanationCacheTests : IDisposable
{
    private readonly string root = Directory.CreateTempSubdirectory("nootbook-explain-").FullName;

    [Fact]
    public async Task SavedExplanation_IsFoundForTheSameRequestAndModelOnly()
    {
        var cache = new JsonSubtitleExplanationCache(root);
        var request = new SubtitleExplanationRequest("en", "zh-Hant", "Speed it up", "Speed it up, Thom!", "Two minutes left!", "Vivacissimo!");
        var explanation = new SubtitleExplanation("加快速度", "催促對方。", "Speed it up, we're late.", "快點，湯姆！") { Pattern = "speed + it + up" };

        Assert.Null(await cache.FindAsync(request, "model-a"));
        await cache.SaveAsync(request, "model-a", explanation);

        Assert.Equal(explanation, await new JsonSubtitleExplanationCache(root).FindAsync(request, "model-a"));
        Assert.Null(await cache.FindAsync(request, "model-b"));
        Assert.Null(await cache.FindAsync(request with { NextLine = null }, "model-a"));
    }

    [Fact]
    public async Task DamagedCache_IsTreatedAsEmpty()
    {
        await File.WriteAllTextAsync(Path.Combine(root, "subtitle-explanations.json"), "{ not json");
        Assert.Null(await new JsonSubtitleExplanationCache(root).FindAsync(new("en", "zh-Hant", "a", "a b"), "m"));
    }

    public void Dispose() => Directory.Delete(root, recursive: true);
}
