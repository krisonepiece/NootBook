using CommunityToolkit.Mvvm.Input;

namespace NootBook.Desktop.ViewModels;

/// <summary>Shared speech controls for notebook cards and personal collections.</summary>
public interface ISpeechPlaybackModel
{
    /// <summary>Speak the supplied text.</summary>
    IAsyncRelayCommand<string?> ReadAloudCommand { get; }
    /// <summary>Current speech rate.</summary>
    double SpeechSpeed { get; set; }
    /// <summary>Increase the speech rate.</summary>
    IRelayCommand IncreaseSpeechSpeedCommand { get; }
    /// <summary>Decrease the speech rate.</summary>
    IRelayCommand DecreaseSpeechSpeedCommand { get; }
}
