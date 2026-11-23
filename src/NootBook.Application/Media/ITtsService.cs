namespace NootBook.Application.Media;

/// <summary>Generates playable speech from local text.</summary>
public interface ITtsService
{
    /// <summary>Returns the local path of a synthesized clip.</summary>
    Task<string> SynthesizeAsync(string text, string language, double speed, CancellationToken cancellationToken = default);
}
