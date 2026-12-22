using NootBook.Tests.Fakes;

namespace NootBook.Tests.Desktop;

public sealed class TestDirectoryTests
{
    [Fact]
    public async Task Delete_WaitsForAFileThatIsReleasedShortlyAfterwards()
    {
        var root = Directory.CreateTempSubdirectory("nootbook-delete-test-").FullName;
        var held = File.Open(Path.Combine(root, "learning.db"), FileMode.Create, FileAccess.ReadWrite, FileShare.None);
        var release = Task.Run(async () =>
        {
            await Task.Delay(200);
            held.Dispose();
        });

        TestDirectory.Delete(root);

        await release;
        Assert.False(Directory.Exists(root));
    }

    [Fact]
    public void Delete_StillFailsWhenAFileStaysOpen()
    {
        var root = Directory.CreateTempSubdirectory("nootbook-delete-test-").FullName;
        using (File.Open(Path.Combine(root, "learning.db"), FileMode.Create, FileAccess.ReadWrite, FileShare.None))
            Assert.Throws<IOException>(() => TestDirectory.Delete(root, TimeSpan.FromMilliseconds(150)));

        TestDirectory.Delete(root);
    }
}
