using NootBook.Infrastructure.Persistence;

namespace NootBook.Tests.Infrastructure;

public sealed class JsonFileTests : IDisposable
{
    private readonly string root = Path.Combine(Path.GetTempPath(), "nootbook-json-" + Guid.NewGuid().ToString("N"));

    [Fact]
    public async Task WriteAtomicAsync_Cancelled_KeepsPreviousFileAndRemovesTemporary()
    {
        Directory.CreateDirectory(root);
        var output = Path.Combine(root, "output.json");
        await File.WriteAllTextAsync(output, "previous");
        using var cancellation = new CancellationTokenSource();
        await cancellation.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => JsonFile.WriteAtomicAsync(output, new { Text = "next" }, cancellation.Token));

        Assert.Equal("previous", await File.ReadAllTextAsync(output));
        Assert.Single(Directory.GetFiles(root));
    }

    public void Dispose()
    {
        if (Directory.Exists(root))
        {
            Directory.Delete(root, true);
        }
    }
}
