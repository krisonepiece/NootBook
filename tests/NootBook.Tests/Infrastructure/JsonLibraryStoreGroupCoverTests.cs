using NootBook.Infrastructure.Persistence;

namespace NootBook.Tests.Infrastructure;

public sealed class JsonLibraryStoreGroupCoverTests : IDisposable
{
    private readonly string root = Directory.CreateTempSubdirectory("nootbook-library-").FullName;

    [Fact]
    public async Task GroupCovers_AreSetReplacedAndCleared()
    {
        var store = new JsonLibraryStore(Path.Combine(root, "library.json"));
        var series = Guid.NewGuid();

        Assert.Empty(await store.ListGroupCoversAsync());
        await store.UpdateGroupCoverAsync(series, "a.png");
        await store.UpdateGroupCoverAsync(series, "b.png");
        Assert.Equal("b.png", (await new JsonLibraryStore(Path.Combine(root, "library.json")).ListGroupCoversAsync())[series]);
        await store.UpdateGroupCoverAsync(series, null);
        Assert.Empty(await store.ListGroupCoversAsync());
    }

    public void Dispose() => Directory.Delete(root, recursive: true);
}
