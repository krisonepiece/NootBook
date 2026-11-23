using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using NootBook.Application.Media;

namespace NootBook.Infrastructure.Media;

/// <summary>
/// Plays local WAV files through Windows when available, with <c>ffplay</c> for other formats and platforms.
/// Each <see cref="Play"/> stops the previous clip on this player.
/// </summary>
/// <param name="ffplayPath">Optional override for the ffplay executable.</param>
public sealed class FfplayAudioPlayer(string? ffplayPath = null) : IAudioPlayer, IDisposable
{
    private const uint SoundAsync = 0x0001;
    private const uint SoundNoDefault = 0x0002;
    private const uint SoundFilename = 0x00020000;
    private static readonly Lock WaveGate = new();
    private static FfplayAudioPlayer? waveOwner;
    private readonly Lock gate = new();
    private Process? current;

    [DllImport("winmm.dll", EntryPoint = "PlaySoundW", ExactSpelling = true, CharSet = CharSet.Unicode)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool PlaySound(string? path, nint module, uint flags);

    /// <inheritdoc />
    /// <exception cref="FileNotFoundException">ffplay cannot be started.</exception>
    public void Play(string path)
    {
        var fullPath = Path.GetFullPath(path);
        lock (gate)
        {
            StopCurrent();
            if (OperatingSystem.IsWindows() &&
                string.Equals(Path.GetExtension(fullPath), ".wav", StringComparison.OrdinalIgnoreCase) &&
                TryPlayWave(fullPath))
                return;

            var executable = ffplayPath ?? MediaToolLocator.Resolve("ffplay");
            var startInfo = new ProcessStartInfo(executable)
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                ArgumentList = { "-nodisp", "-autoexit", "-loglevel", "quiet", fullPath },
            };
            try
            {
                current = Process.Start(startInfo);
            }
            catch (Win32Exception exception)
            {
                throw new FileNotFoundException($"Cannot start '{executable}'. Install FFmpeg (ffplay) for audio preview.", executable, exception);
            }
        }
    }

    /// <inheritdoc />
    public void Stop()
    {
        lock (gate)
        {
            StopCurrent();
        }
    }

    /// <inheritdoc />
    public void Dispose() => Stop();

    private bool TryPlayWave(string path)
    {
        lock (WaveGate)
        {
            try
            {
                if (!PlaySound(path, 0, SoundAsync | SoundNoDefault | SoundFilename))
                    return false;

                waveOwner = this;
                return true;
            }
            catch (Exception exception) when (exception is DllNotFoundException or EntryPointNotFoundException)
            {
                return false;
            }
        }
    }

    private void StopCurrent()
    {
        lock (WaveGate)
        {
            if (ReferenceEquals(waveOwner, this))
            {
                PlaySound(null, 0, 0);
                waveOwner = null;
            }
        }

        try
        {
            if (current is { HasExited: false })
            {
                current.Kill(entireProcessTree: true);
            }
        }
        catch (InvalidOperationException)
        {
            // Exited between the check and the kill.
        }

        current?.Dispose();
        current = null;
    }
}
