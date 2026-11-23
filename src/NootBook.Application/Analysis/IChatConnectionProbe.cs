namespace NootBook.Application.Analysis;

/// <summary>Tests an OpenAI-compatible endpoint with a minimal chat request.</summary>
public interface IChatConnectionProbe
{
    /// <summary>Sends a synthetic greeting and verifies that the endpoint returns a chat reply.</summary>
    Task ProbeAsync(CancellationToken cancellationToken = default);
}
