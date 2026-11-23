namespace NootBook.Application.Analysis;

/// <summary>
/// Lets a long-running analysis surface provider waits (rate limits, retries) through its existing progress channel
/// without threading a callback through every provider interface.
/// </summary>
public static class AiRequestActivity
{
    private static readonly AsyncLocal<Action<string>?> Listener = new();

    /// <summary>Routes status messages raised by AI requests in this async flow to <paramref name="progress"/>.</summary>
    /// <returns>A scope that restores the previous listener.</returns>
    public static IDisposable Listen(Action<string>? progress)
    {
        var previous = Listener.Value;
        Listener.Value = progress;
        return new Scope(previous);
    }

    /// <summary>Reports a status message to the current listener, if any.</summary>
    public static void Report(string message)
    {
        try
        {
            Listener.Value?.Invoke(message);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            // Progress display must never fail a request.
        }
    }

    private sealed class Scope(Action<string>? previous) : IDisposable
    {
        public void Dispose() => Listener.Value = previous;
    }
}

/// <summary>Marks provider errors where output stopped at its limit, so the batch can be retried in smaller parts.</summary>
public static class AiOutputLimit
{
    private const string Key = "NootBook.AiOutputTruncated";

    /// <summary>Creates an invalid-data error flagged as truncated output.</summary>
    public static InvalidDataException Truncated(string message)
    {
        var exception = new InvalidDataException(message);
        exception.Data[Key] = true;
        return exception;
    }

    /// <summary>Whether the error, or one it wraps, reports truncated output.</summary>
    public static bool IsTruncated(Exception? exception)
    {
        for (; exception is not null; exception = exception.InnerException)
        {
            if (exception.Data[Key] is true)
                return true;
        }

        return false;
    }
}
