using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Media;
using NootBook.Desktop.Services;

namespace NootBook.Desktop.Views;

/// <summary>Central settings page for appearance, AI, and offline speech.</summary>
public partial class SettingsView : UserControl
{
    private readonly LocalSpeechSettings speech = new();
    private readonly string? preferencesPath;
    private SpeechSettings? speechSettings;
    private bool speechLoadFailed;
    // Settings save as soon as a value changes; this stays false while the page fills in saved values.
    private bool autoSave;

    /// <summary>Creates the settings page with saved appearance preferences.</summary>
    public SettingsView() : this(null) { }

    internal SettingsView(string? preferencesPath)
    {
        this.preferencesPath = preferencesPath;
        InitializeComponent();
        var saved = DesktopPreferences.Load(preferencesPath);
        LanguageInput.SelectedIndex = saved.Language == "en" ? 1 : 0;
        ThemeInput.SelectedIndex = saved.Theme switch { "light" => 1, "dark" => 2, _ => 0 };
        AccentInput.Text = saved.Accent;
        SetVideoChoices(Array.IndexOf(DesktopPreferences.PlaybackRates.ToArray(), saved.VideoSpeed),
            Array.IndexOf(DesktopPreferences.SentencePlayCounts.ToArray(), saved.SentencePlayCount), saved.FollowPauseSeconds);
        SubtitleSizeInput.Value = saved.SubtitleSize;
        SpeechSpeedInput.Value = (decimal)saved.SpeechSpeed;
        AudioPaddingInput.Value = saved.AudioPaddingMs;
        autoSave = true;
    }

    private void OnAppearanceChanged(object? sender, RoutedEventArgs e) { if (autoSave) OnSave(sender, new RoutedEventArgs()); }
    private void OnVideoChanged(object? sender, RoutedEventArgs e) { if (autoSave) OnSaveVideo(sender, new RoutedEventArgs()); }
    private void OnSpeechChanged(object? sender, RoutedEventArgs e) { if (autoSave) OnSaveSpeech(sender, new RoutedEventArgs()); }
    private void OnSubtitleAudioChanged(object? sender, RoutedEventArgs e) { if (autoSave) OnSaveSubtitleAudio(sender, new RoutedEventArgs()); }

    /// <inheritdoc />
    protected override async void OnLoaded(RoutedEventArgs e)
    {
        base.OnLoaded(e);
        if (DataContext is ViewModels.SettingsViewModel { ShowUpdates: true })
            Sections.SelectedItem = UpdatesSection;
        await RefreshVoicesAsync();
    }

    private void OnPreset(object? sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: string color })
            AccentInput.Text = color;
    }

    private void OnAccentChanged(object? sender, TextChangedEventArgs e)
    {
        if (AccentPreview is { } preview)
            preview.Background = DesktopPreferences.TryReadAccent(AccentInput.Text?.Trim(), out var accent)
                ? new SolidColorBrush(accent) : Brushes.Transparent;
        if (autoSave && DesktopPreferences.TryReadAccent(AccentInput.Text?.Trim(), out _))
            OnSave(sender, new RoutedEventArgs());
    }

    private async void OnSave(object? sender, RoutedEventArgs e)
    {
        var accent = AccentInput.Text?.Trim();
        if (!DesktopPreferences.TryReadAccent(accent, out _))
        {
            Status.Text = UiStrings.Get("UiInvalidAccent");
            return;
        }
        var language = (LanguageInput.SelectedItem as ComboBoxItem)?.Tag as string ?? "zh-Hant";
        var theme = (ThemeInput.SelectedItem as ComboBoxItem)?.Tag as string ?? "system";
        var updated = await SavePreferencesAsync(SaveButton, Status,
            saved => saved with { Language = language, Theme = theme, Accent = accent! });
        if (updated is not null && Avalonia.Application.Current is { } app)
        {
            updated.Apply(app);
            SetVideoChoices(VideoSpeedInput.SelectedIndex, SentencePlayCountInput.SelectedIndex, FollowPauseInput.SelectedIndex);
            ShowCurrentVoices();
            Status.Text = UiStrings.Get("UiSaved");
        }
    }

    private void SetVideoChoices(int speed, int count, int pause)
    {
        var wasSaving = autoSave;
        autoSave = false;
        VideoSpeedInput.ItemsSource = DesktopPreferences.PlaybackRates.Select(rate => $"{rate:0.##}×").ToArray();
        SentencePlayCountInput.ItemsSource = DesktopPreferences.SentencePlayCounts.Select(value => value == 0
            ? UiStrings.Get("UiLoopUnlimited") : string.Format(UiStrings.Get("UiLoopPlayTimes"), value)).ToArray();
        FollowPauseInput.ItemsSource = new[] { UiStrings.Get("UiFollowPauseManual") }.Concat(Enumerable.Range(1, 5)
            .Select(seconds => string.Format(UiStrings.Get(seconds == 1 ? "UiFollowPauseOneSecond" : "UiFollowPauseSeconds"), seconds))).ToArray();
        VideoSpeedInput.SelectedIndex = speed;
        SentencePlayCountInput.SelectedIndex = count;
        FollowPauseInput.SelectedIndex = pause;
        autoSave = wasSaving;
    }

    private async void OnSaveVideo(object? sender, RoutedEventArgs e)
    {
        if (VideoSpeedInput.SelectedIndex < 0 || SentencePlayCountInput.SelectedIndex < 0 || FollowPauseInput.SelectedIndex < 0 ||
            !TryReadWholeNumber(SubtitleSizeInput, out var size))
        {
            VideoStatus.Text = UiStrings.Get("UiVideoPreferenceInputError");
            return;
        }
        var speed = DesktopPreferences.PlaybackRates[VideoSpeedInput.SelectedIndex];
        var count = DesktopPreferences.SentencePlayCounts[SentencePlayCountInput.SelectedIndex];
        var pause = FollowPauseInput.SelectedIndex;
        await SavePreferencesAsync(SaveVideo, VideoStatus,
            saved => saved with
            {
                VideoSpeed = speed,
                SubtitleSize = size,
                SentencePlayCount = count,
                FollowPauseSeconds = pause,
            });
    }

    private async void OnSaveSpeech(object? sender, RoutedEventArgs e)
    {
        if (SpeechSpeedInput.Value is not { } speed || speed is < 0.5m or > 2m)
        {
            SpeechStatus.Text = UiStrings.Get("UiSpeechPreferenceInputError");
            return;
        }
        await SavePreferencesAsync(SaveSpeech, SpeechStatus, saved => saved with { SpeechSpeed = (double)speed });
    }

    private async void OnSaveSubtitleAudio(object? sender, RoutedEventArgs e)
    {
        if (!TryReadWholeNumber(AudioPaddingInput, out var padding))
        {
            SubtitleAudioStatus.Text = UiStrings.Get("UiSubtitleAudioPreferenceInputError");
            return;
        }
        await SavePreferencesAsync(SaveSubtitleAudio, SubtitleAudioStatus,
            saved => saved with { AudioPaddingMs = padding });
    }

    internal static bool TryReadWholeNumber(NumericUpDown input, out int result)
    {
        result = 0;
        if (input.Value is not { } value || value < input.Minimum || value > input.Maximum || value != decimal.Truncate(value))
            return false;
        result = (int)value;
        return true;
    }

    private async Task<DesktopPreferences?> SavePreferencesAsync(Button button, TextBlock status,
        Func<DesktopPreferences, DesktopPreferences> edit)
    {
        button.IsEnabled = false;
        try
        {
            var updated = await DesktopPreferences.UpdateAsync(edit, preferencesPath);
            status.Text = UiStrings.Get("UiSaved");
            return updated;
        }
        catch (Exception exception)
        {
            DesktopDiagnostics.Failure(UiStrings.Get("UiSavePreferencesFailed"), exception);
            status.Text = UiStrings.Get("UiSavePreferencesFailed");
            return null;
        }
        finally
        {
            button.IsEnabled = true;
        }
    }

    private async void OnSpeech(object? sender, RoutedEventArgs e)
    {
        if (TopLevel.GetTopLevel(this) is Window owner)
        {
            await PiperVoiceSettings.ShowAsync(owner);
            await RefreshVoicesAsync();
            await PiperRuntime.RefreshAsync();
        }
    }

    private async void OnClearSpeechCache(object? sender, RoutedEventArgs e)
    {
        ClearSpeechCache.IsEnabled = false;
        try
        {
            var removed = await Task.Run(LocalSpeechSettings.ClearCacheAsync);
            SpeechCacheStatus.Text = string.Format(UiStrings.Get("UiSpeechCacheCleared"), removed);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            SpeechCacheStatus.Text = string.Format(UiStrings.Get("UiSpeechCacheFailed"), UiStrings.ErrorDetail(exception));
        }
        finally { ClearSpeechCache.IsEnabled = true; }
    }

    private async Task RefreshVoicesAsync()
    {
        try
        {
            speechSettings = await speech.LoadAsync();
            speechLoadFailed = false;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or InvalidDataException or System.Text.DecoderFallbackException)
        {
            speechLoadFailed = true;
            DesktopDiagnostics.Failure("Could not read speech settings.", exception);
        }
        ShowCurrentVoices();
    }

    private void ShowCurrentVoices()
    {
        CurrentVoices.Children.Clear();
        if (speechLoadFailed)
        {
            AddVoiceText(UiStrings.Get("UiVoiceSettingsUnavailable"));
            return;
        }

        if (speechSettings?.Voices is { } voices)
            foreach (var (language, model) in voices.OrderBy(entry => entry.Key, StringComparer.OrdinalIgnoreCase))
                AddModel(language, model);
        if (speechSettings?.Model is { } fallback && !string.IsNullOrWhiteSpace(fallback))
            AddModel(UiStrings.Get("UiVoiceFallback"), fallback);
        if (CurrentVoices.Children.Count == 0)
            AddVoiceText(UiStrings.Get("UiNoCurrentVoices"));
    }

    private void AddModel(string label, string model)
    {
        var path = model?.Trim() ?? "";
        var name = Path.GetFileNameWithoutExtension(path);
        var status = LocalSpeechSettings.HasModelFiles(path) ? "" : $" · {UiStrings.Get("UiVoiceFilesMissing")}";
        AddVoiceText($"{label} · {name}{status}");
    }

    private void AddVoiceText(string text) =>
        CurrentVoices.Children.Add(new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap });
}
