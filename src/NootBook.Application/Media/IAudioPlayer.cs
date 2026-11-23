namespace NootBook.Application.Media;

/// <summary>Plays a short local audio clip for preview. Starting a new clip stops the previous one.</summary>
public interface IAudioPlayer
{
    /// <summary>Starts playing <paramref name="path"/>.</summary>
    void Play(string path);

    /// <summary>Stops the current clip, if any.</summary>
    void Stop();
}
