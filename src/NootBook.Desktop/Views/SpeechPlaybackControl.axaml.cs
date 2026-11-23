using Avalonia;
using Avalonia.Controls;
using NootBook.Desktop.ViewModels;

namespace NootBook.Desktop.Views;

/// <summary>Joined speech playback and compact speech rate controls.</summary>
public partial class SpeechPlaybackControl : UserControl
{
    /// <summary>Notebook owning the playback command and shared speech rate.</summary>
    public static readonly StyledProperty<ISpeechPlaybackModel?> ModelProperty =
        AvaloniaProperty.Register<SpeechPlaybackControl, ISpeechPlaybackModel?>(nameof(Model));

    /// <summary>Text spoken when the playback button is pressed.</summary>
    public static readonly StyledProperty<string?> TextProperty =
        AvaloniaProperty.Register<SpeechPlaybackControl, string?>(nameof(Text));

    /// <summary>Accessible playback action label.</summary>
    public static readonly StyledProperty<string?> LabelProperty =
        AvaloniaProperty.Register<SpeechPlaybackControl, string?>(nameof(Label));

    /// <summary>Notebook owning the playback command and shared speech rate.</summary>
    public ISpeechPlaybackModel? Model { get => GetValue(ModelProperty); set => SetValue(ModelProperty, value); }

    /// <summary>Text spoken when the playback button is pressed.</summary>
    public string? Text { get => GetValue(TextProperty); set => SetValue(TextProperty, value); }

    /// <summary>Accessible playback action label.</summary>
    public string? Label { get => GetValue(LabelProperty); set => SetValue(LabelProperty, value); }

    /// <summary>Creates the joined playback control.</summary>
    public SpeechPlaybackControl() => InitializeComponent();
}
