using System.Security.Cryptography;

namespace NootBook.Infrastructure.Media;

internal static class MediaArchiveDownload
{
    internal static readonly TimeSpan StallTimeout = TimeSpan.FromSeconds(60);
    private static readonly HttpClient Client = new() { Timeout = Timeout.InfiniteTimeSpan };

    /// <summary>
    /// Streams an archive to disk and verifies its hash (SHA-256 unless <paramref name="algorithm"/> says otherwise).
    /// There is no overall time limit; the download fails only when no data arrives for <see cref="StallTimeout"/>.
    /// A lost connection is an <see cref="HttpRequestException"/>, so an <see cref="IOException"/> always means the disk.
    /// </summary>
    internal static async Task DownloadAsync(string url, string path, long expectedBytes, string hash,
        IProgress<long>? bytes, CancellationToken token, bool requireExactLength = true,
        HashAlgorithmName? algorithm = null, TimeSpan? stallTimeout = null)
    {
        var stallAfter = stallTimeout ?? StallTimeout;
        using var stall = CancellationTokenSource.CreateLinkedTokenSource(token);
        try
        {
            stall.CancelAfter(stallAfter);
            using var response = await Client.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, stall.Token);
            response.EnsureSuccessStatusCode();
            await using var input = await response.Content.ReadAsStreamAsync(stall.Token);
            await using var output = File.Create(path);
            using var digest = IncrementalHash.CreateHash(algorithm ?? HashAlgorithmName.SHA256);
            var buffer = new byte[64 * 1024];
            long length = 0;
            int count;
            bytes?.Report(0);
            while (true)
            {
                stall.CancelAfter(stallAfter);
                if ((count = await ReadAsync(input, buffer, stall.Token)) == 0)
                    break;
                length += count;
                if (length > expectedBytes)
                    throw new InvalidDataException("The downloaded archive exceeds its expected size.");
                digest.AppendData(buffer, 0, count);
                await output.WriteAsync(buffer.AsMemory(0, count), stall.Token);
                bytes?.Report(length);
            }

            if ((requireExactLength && length != expectedBytes) ||
                !Convert.ToHexString(digest.GetHashAndReset()).Equals(hash, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("The downloaded archive failed verification.");
        }
        catch (OperationCanceledException exception) when (!token.IsCancellationRequested)
        {
            throw new TimeoutException("The download stopped receiving data.", exception);
        }
    }

    private static async Task<int> ReadAsync(Stream input, byte[] buffer, CancellationToken token)
    {
        try
        {
            return await input.ReadAsync(buffer, token);
        }
        catch (IOException exception)
        {
            throw new HttpRequestException("The connection was lost during the download.", exception);
        }
    }
}
