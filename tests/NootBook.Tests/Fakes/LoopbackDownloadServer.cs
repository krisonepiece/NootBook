using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using System.Text;

namespace NootBook.Tests.Fakes;

/// <summary>Real loopback file server whose path picks the fault, so downloads are tested without the internet.</summary>
internal sealed class LoopbackDownloadServer : IAsyncDisposable
{
    internal static readonly TimeSpan SlowDelay = TimeSpan.FromMilliseconds(250);
    internal const int SlowChunks = 24;

    private readonly TcpListener listener = new(IPAddress.Loopback, 0);
    private readonly CancellationTokenSource stop = new();
    private readonly ConcurrentDictionary<string, int> hits = new();
    private readonly Task server;

    public LoopbackDownloadServer()
    {
        new Random(1).NextBytes(Body);
        listener.Start();
        server = RunAsync();
    }

    public byte[] Body { get; } = new byte[200_000];

    /// <summary>Faults: ok, slow, stall, silent (no headers), drop, reset, wrong, http500, stall-once (works on the second request).</summary>
    public string Url(string fault) => $"http://127.0.0.1:{((IPEndPoint)listener.LocalEndpoint).Port}/{fault}";

    private async Task RunAsync()
    {
        var clients = new List<Task>();
        try
        {
            while (true)
                clients.Add(ServeAsync(await listener.AcceptTcpClientAsync(stop.Token)));
        }
        catch (OperationCanceledException) when (stop.IsCancellationRequested)
        {
        }
        await Task.WhenAll(clients);
    }

    private async Task ServeAsync(TcpClient client)
    {
        using var _ = client;
        try
        {
            var stream = client.GetStream();
            using var reader = new StreamReader(stream, Encoding.ASCII, leaveOpen: true);
            var fault = (await reader.ReadLineAsync(stop.Token))!.Split(' ')[1].TrimStart('/');
            while (await reader.ReadLineAsync(stop.Token) is { Length: > 0 })
            {
            }
            if (fault == "stall-once")
                fault = hits.AddOrUpdate(fault, 1, (_, count) => count + 1) == 1 ? "stall" : "ok";
            if (fault == "silent")
                await Task.Delay(Timeout.Infinite, stop.Token);

            var status = fault == "http500" ? "500 Error" : "200 OK";
            await stream.WriteAsync(Encoding.ASCII.GetBytes(
                $"HTTP/1.1 {status}\r\nContent-Length: {Body.Length}\r\nConnection: close\r\n\r\n"), stop.Token);
            if (fault is "ok" or "http500")
            {
                await stream.WriteAsync(Body, stop.Token);
            }
            else if (fault == "wrong")
            {
                await stream.WriteAsync(new byte[Body.Length], stop.Token);
            }
            else if (fault == "slow")
            {
                foreach (var chunk in Body.Chunk(Body.Length / SlowChunks))
                {
                    await Task.Delay(SlowDelay, stop.Token);
                    await stream.WriteAsync(chunk, stop.Token);
                }
            }
            else
            {
                await stream.WriteAsync(Body.AsMemory(0, 50_000), stop.Token);
                if (fault == "stall")
                    await Task.Delay(Timeout.Infinite, stop.Token);
                if (fault == "reset")
                    client.LingerState = new LingerOption(true, 0);
            }
        }
        catch (Exception exception) when (exception is IOException or SocketException || stop.IsCancellationRequested)
        {
            // A cancelled or timed-out caller may close before the response is complete.
        }
    }

    public async ValueTask DisposeAsync()
    {
        await stop.CancelAsync();
        await server;
        listener.Stop();
        stop.Dispose();
    }
}
