using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using NootBook.Application.Analysis;

namespace NootBook.Tests.Fakes;

/// <summary>Real loopback HTTP stand-in. Records requests, never connects to Google or requires credentials.</summary>
internal sealed class LoopbackGeminiServer : IAsyncDisposable
{
    private readonly TcpListener listener = new(IPAddress.Loopback, 0);
    private readonly CancellationTokenSource stop = new();
    private readonly Func<RecordedGeminiRequest, int, GeminiStubResponse> respond;
    private readonly Task server;
    private readonly TaskCompletionSource firstRequest = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public LoopbackGeminiServer(Func<RecordedGeminiRequest, int, GeminiStubResponse> respond)
    {
        this.respond = respond;
        listener.Start();
        BaseUri = new Uri($"http://127.0.0.1:{((IPEndPoint)listener.LocalEndpoint).Port}/");
        server = RunAsync();
    }

    public Uri BaseUri { get; }
    public ConcurrentQueue<RecordedGeminiRequest> Requests { get; } = new();
    public Task FirstRequest => firstRequest.Task;

    public static GeminiStubResponse Success(RecordedGeminiRequest request)
    {
        var batch = request.ReadBatch();
        return CardResponse(batch.Items.Select(i => Card(i.DialogueId, i.OriginalText)).ToArray());
    }

    public static object Card(Guid dialogueId, string quote, string kind = "phrase", int followingCues = 0, string cefrLevel = "B1") =>
        new { dialogueId, kind, quote, meaning = "合成釋義", usage = "合成解說", pattern = "合成句型", example = "Synthetic example.", followingCues, cefrLevel };

    public static GeminiStubResponse CardResponse(params object[] cards) =>
        new(200, Envelope(JsonSerializer.Serialize(new { cards })));

    public static string Envelope(string text, string finishReason = "STOP") => JsonSerializer.Serialize(new
    {
        candidates = new[]
        {
            new
            {
                finishReason,
                content = new
                {
                    parts = new[]
                    {
                        new { text = "Not user-facing reasoning", thought = true },
                        new { text, thought = false },
                    },
                },
            },
        },
    });

    private async Task RunAsync()
    {
        try
        {
            while (!stop.IsCancellationRequested)
            {
                using var client = await listener.AcceptTcpClientAsync(stop.Token);
                await using var stream = client.GetStream();
                try
                {
                    var request = await ReadRequestAsync(stream, stop.Token);
                    Requests.Enqueue(request);
                    firstRequest.TrySetResult();
                    var response = respond(request, Requests.Count);
                    await Task.Delay(response.Delay, stop.Token);
                    var body = Encoding.UTF8.GetBytes(response.Body);
                    var headers = Encoding.ASCII.GetBytes(
                        $"HTTP/1.1 {response.Status} Stub\r\nContent-Type: application/json\r\nContent-Length: {body.Length}\r\nConnection: close\r\n" +
                        $"{response.Headers}\r\n");
                    await stream.WriteAsync(headers, stop.Token);
                    await stream.WriteAsync(body, stop.Token);
                }
                catch (Exception exception) when (exception is IOException or SocketException)
                {
                    // A cancelled or timed-out caller may close before the delayed response is written.
                }
            }
        }
        catch (OperationCanceledException) when (stop.IsCancellationRequested)
        {
        }
    }

    private static async Task<RecordedGeminiRequest> ReadRequestAsync(NetworkStream stream, CancellationToken cancellationToken)
    {
        var header = new List<byte>();
        var single = new byte[1];
        while (true)
        {
            await stream.ReadExactlyAsync(single, cancellationToken);
            header.Add(single[0]);
            if (header.Count >= 4 && header.TakeLast(4).SequenceEqual("\r\n\r\n"u8.ToArray()))
            {
                break;
            }

            if (header.Count > 16_384)
            {
                throw new InvalidDataException("Test request headers exceeded the limit.");
            }
        }

        var lines = Encoding.ASCII.GetString(header.ToArray()).Split("\r\n", StringSplitOptions.RemoveEmptyEntries);
        var headers = lines.Skip(1).Select(line => line.Split(':', 2))
            .ToDictionary(pair => pair[0], pair => pair[1].Trim(), StringComparer.OrdinalIgnoreCase);
        var body = new byte[int.Parse(headers["Content-Length"], System.Globalization.CultureInfo.InvariantCulture)];
        await stream.ReadExactlyAsync(body, cancellationToken);
        return new RecordedGeminiRequest(lines[0], headers, Encoding.UTF8.GetString(body));
    }

    public async ValueTask DisposeAsync()
    {
        await stop.CancelAsync();
        await server;
        listener.Stop();
        stop.Dispose();
    }
}

internal sealed record RecordedGeminiRequest(string RequestLine, IReadOnlyDictionary<string, string> Headers, string Body)
{
    public SubtitleAnalysisBatch ReadBatch()
    {
        using var document = JsonDocument.Parse(Body);
        var data = document.RootElement.GetProperty("contents")[0].GetProperty("parts")[0].GetProperty("text").GetString()!;
        return JsonSerializer.Deserialize<SubtitleAnalysisBatch>(data, new JsonSerializerOptions(JsonSerializerDefaults.Web))!;
    }
}

internal sealed record GeminiStubResponse(int Status, string Body, string Headers = "", TimeSpan Delay = default);
