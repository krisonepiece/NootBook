using System.Runtime.InteropServices;
using NootBook.Application.Common;

namespace NootBook.Infrastructure.Media;

/// <summary>Explicit Windows WAV recording kept outside notebook and backup storage.</summary>
public sealed class LocalShadowRecording : IDisposable
{
    private readonly Func<string, uint> command;
    private readonly string root;
    private string? alias;
    private string? destination;

    /// <summary>Records into <paramref name="root"/>, or the app's Recordings folder.</summary>
    /// <param name="root">Recording folder.</param>
    /// <param name="command">MCI command sender; replaced in tests.</param>
    public LocalShadowRecording(string? root = null, Func<string, uint>? command = null)
    {
        this.root = Path.GetFullPath(root ?? LocalApplicationStorage.GetPath("Recordings"));
        this.command = command ?? (text => SendCommand(text, null, 0, 0));
    }

    /// <summary>Whether a recording is in progress.</summary>
    public bool IsRecording => alias is not null;

    /// <summary>Where the recording for one line of one notebook is stored.</summary>
    public string GetPath(Guid notebook, Guid dialogue) => Path.Combine(root, notebook.ToString("D"), dialogue.ToString("D") + ".wav");

    /// <summary>Starts recording the microphone for a line.</summary>
    public void Start(Guid notebook, Guid dialogue)
    {
        if (IsRecording) throw new InvalidOperationException("A recording is already in progress.");
        var path = GetPath(notebook, dialogue);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var recordingAlias = "noot" + Guid.NewGuid().ToString("N");
        Execute($"open new type waveaudio alias {recordingAlias}");
        alias = recordingAlias;
        destination = path;
        try
        {
            Execute($"set {alias} time format milliseconds bitspersample 16 channels 1 samplespersec 16000 bytespersec 32000 alignment 2");
            Execute($"record {alias} to 60000");
        }
        catch { Cancel(); throw; }
    }

    /// <summary>Stops recording and replaces the line's previous recording.</summary>
    public string Stop()
    {
        if (alias is null || destination is null)
            throw new InvalidOperationException("No recording is in progress.");
        string? temporary = null;
        string? staged = null;
        try
        {
            Execute($"stop {alias}");
            // MCI rejects long absolute paths with error 304.
            temporary = Path.GetTempFileName();
            Execute($"save {alias} \"{temporary}\" wait");
            Execute($"close {alias}");
            alias = null;
            if (new FileInfo(temporary).Length <= 44)
                throw new IOException("The microphone did not produce an audio recording.");

            // Stage beside the destination so the final replace stays on the same volume.
            staged = destination + "." + Guid.NewGuid().ToString("N") + ".tmp";
            File.Copy(temporary, staged);
            File.Move(staged, destination, overwrite: true);
            return destination;
        }
        finally
        {
            Cancel();
            if (temporary is not null) File.Delete(temporary);
            if (staged is not null) File.Delete(staged);
        }
    }

    /// <summary>Discards the recording in progress.</summary>
    public void Cancel()
    {
        if (alias is { } current) command($"close {current}");
        alias = null;
        destination = null;
    }

    private void Execute(string text)
    {
        var error = command(text);
        if (error != 0) throw new IOException($"Windows microphone error {error}.");
    }

    /// <inheritdoc />
    public void Dispose() => Cancel();

    [DllImport("winmm.dll", EntryPoint = "mciSendStringW", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern uint SendCommand(string command, System.Text.StringBuilder? result, uint length, nint callback);
}
