using System.ComponentModel;
using System.Diagnostics;

namespace NootBook.Infrastructure.Media;

/// <summary>Runs FFmpeg tools with an argument list (no shell string) and kills the whole process tree on cancellation.</summary>
internal static class MediaProcess
{
    private const int MaxErrorLength = 3000;

    /// <summary>Runs <paramref name="executable"/> and returns standard output.</summary>
    /// <exception cref="FileNotFoundException">The executable cannot be started.</exception>
    /// <exception cref="InvalidOperationException">The process exits with a non-zero code.</exception>
    public static async Task<string> RunAsync(string executable, IEnumerable<string> arguments, CancellationToken cancellationToken,
        IReadOnlyDictionary<string, string?>? environment = null, string? workingDirectory = null)
    {
        var startInfo = new ProcessStartInfo(executable)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardError = true,
            RedirectStandardOutput = true,
        };
        if (workingDirectory is not null)
            startInfo.WorkingDirectory = workingDirectory;
        foreach (var argument in arguments)
        {
            startInfo.ArgumentList.Add(argument);
        }
        if (environment is not null)
        {
            foreach (var (key, value) in environment)
            {
                if (value is null)
                    startInfo.Environment.Remove(key);
                else
                    startInfo.Environment[key] = value;
            }
        }

        using var process = Start(startInfo);
        var output = process.StandardOutput.ReadToEndAsync(CancellationToken.None);
        var errors = process.StandardError.ReadToEndAsync(CancellationToken.None);
        try
        {
            await process.WaitForExitAsync(cancellationToken);
        }
        catch
        {
            try
            {
                if (!process.HasExited)
                {
                    process.Kill(entireProcessTree: true);
                }
            }
            catch (InvalidOperationException)
            {
                // Already exited between the check and the kill.
            }

            await process.WaitForExitAsync(CancellationToken.None);
            await Task.WhenAll(output, errors);
            throw;
        }

        await Task.WhenAll(output, errors);
        if (process.ExitCode != 0)
        {
            var message = await errors;
            throw new ExitException(process.ExitCode,
                $"{Path.GetFileName(executable)} exited {process.ExitCode}: {message[..Math.Min(message.Length, MaxErrorLength)]}");
        }

        return await output;
    }

    private static Process Start(ProcessStartInfo startInfo)
    {
        try
        {
            return Process.Start(startInfo) ?? throw new InvalidOperationException($"Cannot start {startInfo.FileName}.");
        }
        catch (Win32Exception exception)
        {
            throw new FileNotFoundException(
                $"Cannot start '{startInfo.FileName}'. Install FFmpeg or pass --ffmpeg/--ffprobe.", startInfo.FileName, exception);
        }
    }

    internal sealed class ExitException(int exitCode, string message) : InvalidOperationException(message)
    {
        internal int ExitCode { get; } = exitCode;
    }
}
