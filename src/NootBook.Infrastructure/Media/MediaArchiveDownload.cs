using System.Security.Cryptography;

namespace NootBook.Infrastructure.Media;

internal static class MediaArchiveDownload
{
    internal static readonly TimeSpan StallTimeout = TimeSpan.FromSeconds(60);
    private static readonly HttpClient Client = new() { Timeout = Timeout.InfiniteTimeSpan };

    /// <summary>
    /// Streams a pinned archive to disk and verifies its SHA-256. There is no overall time limit;
    /// the download fails only when no data arrives for <see cref="StallTimeout"/>.
    /// </summary>
    internal static async Task DownloadAsync(string url, string path, long expectedBytes, string sha256,
        IProgress<long>? bytes, CancellationToken token, bool requireExactLength = true)
    {
        using var stall = CancellationTokenSource.CreateLinkedTokenSource(token);
        try
        {
            stall.CancelAfter(StallTimeout);
            using var response = await Client.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, stall.Token);
            response.EnsureSuccessStatusCode();
            await using var input = await response.Content.ReadAsStreamAsync(stall.Token);
            await using var output = File.Create(path);
            using var digest = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            var buffer = new byte[64 * 1024];
            long length = 0;
            int count;
            bytes?.Report(0);
            while (true)
            {
                stall.CancelAfter(StallTimeout);
                if ((count = await input.ReadAsync(buffer, stall.Token)) == 0)
                    break;
                length += count;
                if (length > expectedBytes)
                    throw new InvalidDataException("The downloaded archive exceeds its expected size.");
                digest.AppendData(buffer, 0, count);
                await output.WriteAsync(buffer.AsMemory(0, count), stall.Token);
                bytes?.Report(length);
            }

            if ((requireExactLength && length != expectedBytes) ||
                !Convert.ToHexString(digest.GetHashAndReset()).Equals(sha256, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("The downloaded archive failed verification.");
        }
        catch (OperationCanceledException exception) when (!token.IsCancellationRequested)
        {
            throw new TimeoutException("The download stopped receiving data.", exception);
        }
    }
}
