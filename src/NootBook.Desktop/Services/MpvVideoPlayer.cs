using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO.Pipes;
using System.Text;
using System.Text.Json;
using NootBook.Application.Common;
using NootBook.Infrastructure.Media;

namespace NootBook.Desktop.Services;

internal sealed class MpvVideoPlayer : IDisposable
{
    private readonly Process process;
    private readonly NamedPipeClientStream pipe;
    private readonly StreamReader reader;
    private readonly SemaphoreSlim wire = new(1);
    private int requestId;
    private bool fileLoaded;

    internal double Duration { get; private set; }
    internal IReadOnlyList<MpvAudioTrack> AudioTracks { get; private set; } = [];
    internal static MpvRuntimeInstaller Runtime { get; } = new(LocalApplicationStorage.GetPath("MpvRuntime"));

    private MpvVideoPlayer(Process process, string pipeName)
    {
        this.process = process;
        pipe = new NamedPipeClientStream(".", pipeName, PipeDirection.InOut, PipeOptions.Asynchronous);
        reader = new StreamReader(pipe, Encoding.UTF8);
    }

    internal static string? FindExecutable(string? managed)
    {
        var configured = LocalApplicationStorage.GetSetting("MPV")?.Trim();
        return (string.IsNullOrEmpty(configured) ? null : MediaExecutable.Find(configured)) ?? managed ?? MediaExecutable.Find("mpv.exe");
    }

    internal static async Task<MpvVideoPlayer> OpenAsync(string executable, string path, nint window, CancellationToken token)
    {
        var pipeName = $"nootbook-mpv-{Guid.NewGuid():N}";
        var start = new ProcessStartInfo(executable)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
        };
        var windowId = unchecked((uint)window).ToString(CultureInfo.InvariantCulture);
        string[] arguments = ["--no-config", "--no-terminal", "--idle=yes", "--keep-open=yes", "--pause=yes",
            "--no-ytdl", "--no-sub-auto", "--no-audio-file-auto", "--sid=no", "--no-osc", "--input-default-bindings=no",
            "--load-scripts=no", "--access-references=no",
            $"--wid={windowId}", $"--input-ipc-server={pipeName}"];
        foreach (var argument in arguments)
            start.ArgumentList.Add(argument);

        Process process;
        try
        {
            process = Process.Start(start) ?? throw new IOException("mpv.exe");
        }
        catch (Win32Exception ex) when (ex.NativeErrorCode is 2 or 3)
        {
            throw new FileNotFoundException("mpv.exe", executable, ex);
        }

        var player = new MpvVideoPlayer(process, pipeName);
        using var startup = CancellationTokenSource.CreateLinkedTokenSource(token);
        startup.CancelAfter(TimeSpan.FromSeconds(12));
        try
        {
            await player.pipe.ConnectAsync(startup.Token);
            await player.CommandAsync(startup.Token, "loadfile", path);
            while (!player.fileLoaded)
            {
                using var message = await player.ReadAsync(startup.Token);
            }

            if (await player.RequestAsync(startup.Token, "get_property", "track-list") is not { ValueKind: JsonValueKind.Array } tracks)
                throw new UiException("UiVideoNoTrack");
            var streamList = tracks.EnumerateArray().ToArray();
            if (!streamList.Any(track => TrackText(track, "type") == "video" && !TrackFlag(track, "image") && !TrackFlag(track, "albumart")))
                throw new UiException("UiVideoNoTrack");
            player.AudioTracks = streamList.Where(track => TrackText(track, "type") == "audio")
                .Select(track => new MpvAudioTrack(track.GetProperty("id").GetInt32(), TrackText(track, "lang"),
                    TrackText(track, "title"), TrackFlag(track, "selected"))).ToArray();
            if (await player.RequestAsync(startup.Token, "get_property", "duration") is { ValueKind: JsonValueKind.Number } duration)
                player.Duration = duration.GetDouble();
            return player;
        }
        catch (Exception)
        {
            player.Dispose();
            throw;
        }
    }

    internal async Task<double?> PositionAsync(CancellationToken token)
    {
        var response = await RequestAsync(token, "get_property", "time-pos");
        return response is { ValueKind: JsonValueKind.Number } ? response.Value.GetDouble() : null;
    }

    internal async Task<bool> IsPausedAsync(CancellationToken token) =>
        await RequestAsync(token, "get_property", "pause") is { ValueKind: JsonValueKind.True };

    internal async Task SeekAsync(double seconds, CancellationToken token, bool interruptedLoop = false)
    {
        await CommandAsync(token, "seek", seconds, "absolute+exact");
        // Wait for mpv to settle before the window follows its position again.
        var waiting = Stopwatch.StartNew();
        while (await RequestAsync(token, "get_property", "seeking") is { ValueKind: JsonValueKind.True })
        {
            if (waiting.Elapsed >= TimeSpan.FromMilliseconds(400))
            {
                if (!interruptedLoop)
                    return;
                // An in-flight loop rewind can leave the first seek pending after the loop is cleared.
                await CommandAsync(token, "seek", seconds, "absolute+exact");
                interruptedLoop = false;
                waiting.Restart();
            }

            await Task.Delay(25, token);
        }
    }

    internal async Task SetLoopAsync(double? start, double? end, CancellationToken token, int playCount = 0)
    {
        await CommandAsync(token, "set_property", "ab-loop-b", "no");
        await CommandAsync(token, "set_property", "ab-loop-a", start is { } a ? (object)a : "no");
        if (end is { } b)
        {
            await CommandAsync(token, "set_property", "ab-loop-count", playCount == 0 ? "inf" : (object)(playCount - 1));
            await CommandAsync(token, "set_property", "ab-loop-b", b);
        }
    }

    private static string? TrackText(JsonElement track, string name) =>
        track.TryGetProperty(name, out var value) ? value.GetString() : null;

    private static bool TrackFlag(JsonElement track, string name) =>
        track.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.True;

    internal async Task CommandAsync(CancellationToken token, params object[] args) =>
        _ = await RequestAsync(token, args);

    private async Task<JsonElement?> RequestAsync(CancellationToken token, params object[] args)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(TimeSpan.FromSeconds(4));
        await wire.WaitAsync(timeout.Token);
        try
        {
            var id = ++requestId;
            var request = JsonSerializer.Serialize(new { command = args, request_id = id });
            await pipe.WriteAsync(Encoding.UTF8.GetBytes(request + "\n"), timeout.Token);
            while (true)
            {
                using var message = await ReadAsync(timeout.Token);
                var root = message.RootElement;
                if (!root.TryGetProperty("request_id", out var reply) || reply.GetInt32() != id)
                    continue;
                return root.GetProperty("error").GetString() switch
                {
                    "success" => root.TryGetProperty("data", out var value) ? value.Clone() : null,
                    "property unavailable" when args is ["get_property", "time-pos"] => null,
                    "property unavailable" when args is ["get_property", "duration"] => null,
                    var error => throw new IOException(error),
                };
            }
        }
        finally
        {
            wire.Release();
        }
    }

    private async Task<JsonDocument> ReadAsync(CancellationToken token)
    {
        var line = await reader.ReadLineAsync(token) ?? throw new EndOfStreamException();
        var message = JsonDocument.Parse(line);
        var root = message.RootElement;
        if (root.TryGetProperty("event", out var name))
        {
            fileLoaded |= name.GetString() == "file-loaded";
            if (name.GetString() == "end-file" && root.GetProperty("reason").GetString() == "error")
            {
                message.Dispose();
                throw new UiException("UiVideoDecodeFailed");
            }
        }

        return message;
    }

    public void Dispose()
    {
        try
        {
            if (!process.HasExited)
                process.Kill();
        }
        catch (InvalidOperationException)
        {
            // The process exited between the status check and Kill.
        }
        finally
        {
            process.Dispose();
            reader.Dispose();
        }
    }
}

internal sealed record MpvAudioTrack(int Id, string? Language, string? Title, bool Selected)
{
    public override string ToString()
    {
        var track = string.Format(CultureInfo.CurrentCulture, UiStrings.Get("UiVideoAudioTrackNumber"), Id);
        var language = GetLanguageLabel(Language);
        return string.IsNullOrWhiteSpace(Title) ? $"{track} · {language}" : $"{track} · {language} · {Title.Trim()}";
    }

    private static string GetLanguageLabel(string? language)
    {
        var code = language?.Trim().Replace('_', '-');
        if (string.IsNullOrEmpty(code) || code.Equals("und", StringComparison.OrdinalIgnoreCase))
            return UiStrings.Get("UiVideoAudioTrackLanguageMissing");

        var culture = CultureInfo.GetCultures(CultureTypes.NeutralCultures | CultureTypes.SpecificCultures)
            .FirstOrDefault(item => item.Name.Equals(code, StringComparison.OrdinalIgnoreCase) ||
                (item.IsNeutralCulture && item.ThreeLetterISOLanguageName.Equals(code, StringComparison.OrdinalIgnoreCase)));
        return culture?.NativeName ?? code;
    }
}
