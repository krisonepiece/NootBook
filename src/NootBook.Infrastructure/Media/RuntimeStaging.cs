namespace NootBook.Infrastructure.Media;

/// <summary>A temporary install directory that is promoted atomically and always cleaned up.</summary>
internal sealed class RuntimeStaging : IDisposable
{
    private const int MoveAttempts = 10;
    private static readonly TimeSpan MoveRetryDelay = TimeSpan.FromMilliseconds(500);

    internal RuntimeStaging(string root)
    {
        Path = System.IO.Path.Combine(root, ".install-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path);
    }

    internal string Path { get; }

    /// <summary>
    /// Moves a verified directory into place. Antivirus scanners briefly lock newly extracted executables,
    /// so transient access failures are retried; an install finished by another process counts as success.
    /// </summary>
    internal static async Task PromoteAsync(string source, string destination, Func<bool> isInstalled, CancellationToken token)
    {
        for (var attempt = 1; ; attempt++)
        {
            token.ThrowIfCancellationRequested();
            try
            {
                Directory.Move(source, destination);
                return;
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                if (isInstalled())
                    return;
                if (attempt == MoveAttempts)
                    throw;
            }
            await Task.Delay(MoveRetryDelay, token);
        }
    }

    public void Dispose()
    {
        try
        {
            Directory.Delete(Path, recursive: true);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // Leftover staging files are harmless and must not hide the install result.
        }
    }
}
