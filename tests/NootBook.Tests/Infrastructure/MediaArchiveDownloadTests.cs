using System.Security.Cryptography;
using NootBook.Infrastructure.Media;
using NootBook.Tests.Fakes;

namespace NootBook.Tests.Infrastructure;

public sealed class MediaArchiveDownloadTests : IAsyncDisposable
{
    private static readonly TimeSpan ShortStall = TimeSpan.FromMilliseconds(300);
    private readonly DirectoryInfo root = Directory.CreateTempSubdirectory("nootbook-download-");
    private readonly LoopbackDownloadServer server = new();

    [Theory]
    [InlineData("drop")]
    [InlineData("reset")]
    [InlineData("http500")]
    public Task BrokenConnectionIsANetworkFailure(string fault) =>
        Assert.ThrowsAsync<HttpRequestException>(() => DownloadAsync(fault));

    [Theory]
    [InlineData("stall")]
    [InlineData("silent")]
    public Task StalledConnectionTimesOut(string fault) =>
        Assert.ThrowsAsync<TimeoutException>(() => DownloadAsync(fault, ShortStall));

    [Fact]
    public async Task SlowConnectionIsNotCutOff()
    {
        // The whole download takes longer than the stall limit, but data keeps arriving.
        await DownloadAsync("slow", LoopbackDownloadServer.SlowDelay * (LoopbackDownloadServer.SlowChunks - 2));
        Assert.Equal(server.Body, await File.ReadAllBytesAsync(Target));
    }

    [Fact]
    public Task WrongContentFailsVerification() =>
        Assert.ThrowsAsync<InvalidDataException>(() => DownloadAsync("wrong"));

    [Fact]
    public Task DiskFailureStaysAFileFailure() =>
        Assert.ThrowsAsync<DirectoryNotFoundException>(() => DownloadAsync("ok", path: Path.Combine(root.FullName, "missing", "file")));

    [Fact]
    public async Task CancellingIsNotReportedAsAFailure()
    {
        using var cancel = new CancellationTokenSource();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => MediaArchiveDownload.DownloadAsync(server.Url("stall"), Target,
            server.Body.Length, Sha256, new InlineProgress<long>(bytes => { if (bytes > 0) cancel.Cancel(); }), cancel.Token));
    }

    private string Target => Path.Combine(root.FullName, "file");

    private string Sha256 => Convert.ToHexString(SHA256.HashData(server.Body));

    private Task DownloadAsync(string fault, TimeSpan? stallTimeout = null, string? path = null) =>
        MediaArchiveDownload.DownloadAsync(server.Url(fault), path ?? Target, server.Body.Length, Sha256, null,
            CancellationToken.None, stallTimeout: stallTimeout);

    public async ValueTask DisposeAsync()
    {
        await server.DisposeAsync();
        root.Delete(recursive: true);
    }
}
