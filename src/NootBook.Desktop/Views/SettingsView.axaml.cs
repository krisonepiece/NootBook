using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Threading;
using NootBook.Desktop.Services;

namespace NootBook.Desktop.Views;

/// <summary>
/// Settings as one scrolling page: anchor pills on top jump to a section and follow the section in view. Every change
/// applies and saves immediately.
/// </summary>
public partial class SettingsView : UserControl
{
    private readonly LocalSpeechSettings speech = new();
    private readonly string? preferencesPath;
    private readonly List<(StackPanel Section, Button Anchor)> anchors = [];
    private SpeechSettings? speechSettings;
    private bool speechLoadFailed;
    // Settings save as soon as a value changes; this stays false while the page fills in saved values.
    private bool autoSave;
    private string? accent;
    private IDisposable? accentHelp;
    // A clicked anchor stays highlighted while the page sits at the offset it scrolled to, even when the
    // section is too close to the end to reach the top.
    private (StackPanel Section, double Offset)? jump;

    /// <summary>Creates the settings page with saved appearance preferences.</summary>
    public SettingsView() : this(null) { }

    internal SettingsView(string? preferencesPath)
    {
        this.preferencesPath = preferencesPath;
        InitializeComponent();
        var saved = DesktopPreferences.Load(preferencesPath);
        LanguageInput.SelectedIndex = saved.Language == "en" ? 1 : 0;
        ThemeInput.SelectedIndex = saved.Theme switch { "light" => 1, "dark" => 2, _ => 0 };
        BuildSwatches();
        ShowAccent(saved.Accent);
        SetVideoChoices(Array.IndexOf(DesktopPreferences.PlaybackRates.ToArray(), saved.VideoSpeed),
            Array.IndexOf(DesktopPreferences.SentencePlayCounts.ToArray(), saved.SentencePlayCount), saved.FollowPauseSeconds);
        SubtitleSizeInput.Value = saved.SubtitleSize;
        SpeechSpeedInput.Value = (decimal)saved.SpeechSpeed;
        AudioPaddingInput.Value = saved.AudioPaddingMs;
        foreach (var section in new[] { AppearanceSection, VideoSection, SpeechSection, AiSection, AudioSection, ToolsSection,
                     BackupSection, UpdatesSection })
            AddAnchor(section);
        MarkAnchor(AppearanceSection);
        autoSave = true;
    }

    /// <inheritdoc />
    protected override async void OnLoaded(RoutedEventArgs e)
    {
        base.OnLoaded(e);
        if (DataContext is ViewModels.SettingsViewModel { ShowUpdates: true })
            Dispatcher.UIThread.Post(() => JumpTo(UpdatesSection), DispatcherPriority.Loaded);
        await RefreshVoicesAsync();
    }

    private void AddAnchor(StackPanel section)
    {
        var key = (string)section.Tag!;
        var anchor = new Button { Classes = { "anchorTab" } };
        anchor.Bind(ContentProperty, anchor.GetResourceObservable(key));
        anchor.Bind(AutomationProperties.NameProperty, anchor.GetResourceObservable(key));
        anchor.Click += (_, _) => JumpTo(section);
        Anchors.Children.Add(anchor);
        anchors.Add((section, anchor));
    }

    private void JumpTo(StackPanel section)
    {
        if (section.TranslatePoint(default, Sections) is not { } top)
            return;
        var max = Math.Max(0, Scroller.Extent.Height - Scroller.Viewport.Height);
        var offset = Math.Clamp(top.Y, 0, max);
        jump = (section, offset);
        Scroller.Offset = new Vector(Scroller.Offset.X, offset);
        MarkAnchor(section);
    }

    private void OnScrollChanged(object? sender, ScrollChangedEventArgs e)
    {
        if (jump is { } target && Math.Abs(Scroller.Offset.Y - target.Offset) < 1)
        {
            MarkAnchor(target.Section);
            return;
        }
        jump = null;
        var current = anchors[0].Section;
        foreach (var (section, _) in anchors)
            if (section.TranslatePoint(default, Sections) is { } top && top.Y <= Scroller.Offset.Y + 24)
                current = section;
        if (Scroller.Offset.Y > 0 && Scroller.Offset.Y >= Scroller.Extent.Height - Scroller.Viewport.Height - 1)
            current = anchors[^1].Section;
        MarkAnchor(current);
    }

    private void MarkAnchor(StackPanel current)
    {
        foreach (var (section, anchor) in anchors)
            anchor.Classes.Set("selected", ReferenceEquals(section, current));
    }

    private void BuildSwatches()
    {
        foreach (var (hex, labelKey) in AccentPalette.Presets)
        {
            var swatch = new Button
            {
                Classes = { "swatch" }, Tag = hex,
                Content = new Border { Width = 24, Height = 24, CornerRadius = new CornerRadius(12), Background = Brush.Parse(hex) },
            };
            swatch.Bind(ToolTip.TipProperty, swatch.GetResourceObservable(labelKey));
            swatch.Bind(AutomationProperties.NameProperty, swatch.GetResourceObservable(labelKey));
            swatch.Click += (_, _) => ApplyAccent(hex);
            Swatches.Children.Add(swatch);
        }
    }

    private void ShowAccent(string hex)
    {
        accent = hex;
        var wasSaving = autoSave;
        autoSave = false;
        AccentInput.Text = hex;
        autoSave = wasSaving;
        foreach (var swatch in Swatches.Children.OfType<Button>())
            swatch.Classes.Set("selected", string.Equals(swatch.Tag as string, hex, StringComparison.OrdinalIgnoreCase));
        ShowAccentError(null);
    }

    private void ShowAccentError(string? reason)
    {
        AccentRow.IsError = reason is not null;
        accentHelp?.Dispose();
        accentHelp = null;
        if (reason is null)
            accentHelp = AccentRow.Bind(SettingRow.DescriptionProperty, AccentRow.GetResourceObservable("UiAccentHelp"));
        else
            AccentRow.Description = reason;
    }

    private void ApplyAccent(string hex)
    {
        if (AccentPalette.TryApply(hex, out var reason, preferencesPath))
            ShowAccent(AccentPalette.Format(Color.Parse(hex)));
        else
            ShowAccentError(reason);
    }

    private void OnAccentChanged(object? sender, TextChangedEventArgs e)
    {
        if (!autoSave)
            return;
        var text = AccentInput.Text?.Trim() ?? "";
        if (text.Length < 7)
        {
            ShowAccentError(null);
            return;
        }
        if (!string.Equals(text, accent, StringComparison.OrdinalIgnoreCase))
            ApplyAccent(text);
    }

    private void OnAccentLostFocus(object? sender, RoutedEventArgs e)
    {
        var text = AccentInput.Text?.Trim();
        if (string.IsNullOrEmpty(text))
            ShowAccent(accent ?? AccentPalette.DefaultHex);
        else if (!AccentPalette.Validate(text, out _, out var reason))
            ShowAccentError(reason);
    }

    private async void OnLanguageChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (!autoSave)
            return;
        var language = (LanguageInput.SelectedItem as ComboBoxItem)?.Tag as string ?? "zh-Hant";
        if (await SavePreferencesAsync(saved => saved with { Language = language }) is { } updated && Avalonia.Application.Current is { } app)
        {
            updated.Apply(app);
            SetVideoChoices(VideoSpeedInput.SelectedIndex, SentencePlayCountInput.SelectedIndex, FollowPauseInput.SelectedIndex);
            ShowCurrentVoices();
        }
    }

    private async void OnThemeChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (!autoSave)
            return;
        var theme = (ThemeInput.SelectedItem as ListBoxItem)?.Tag as string ?? "system";
        if (await SavePreferencesAsync(saved => saved with { Theme = theme }) is { } updated && Avalonia.Application.Current is { } app)
            updated.Apply(app);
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

    private async void OnVideoChanged(object? sender, RoutedEventArgs e)
    {
        if (!autoSave)
            return;
        if (VideoSpeedInput.SelectedIndex < 0 || SentencePlayCountInput.SelectedIndex < 0 || FollowPauseInput.SelectedIndex < 0 ||
            !TryReadWholeNumber(SubtitleSizeInput, out var size))
        {
            ToastService.Show(UiStrings.Get("UiVideoPreferenceInputError"));
            return;
        }
        var speed = DesktopPreferences.PlaybackRates[VideoSpeedInput.SelectedIndex];
        var count = DesktopPreferences.SentencePlayCounts[SentencePlayCountInput.SelectedIndex];
        var pause = FollowPauseInput.SelectedIndex;
        await SavePreferencesAsync(saved => saved with
        {
            VideoSpeed = speed,
            SubtitleSize = size,
            SentencePlayCount = count,
            FollowPauseSeconds = pause,
        });
    }

    private async void OnSpeechChanged(object? sender, RoutedEventArgs e)
    {
        if (!autoSave)
            return;
        if (SpeechSpeedInput.Value is not { } speed || speed is < 0.5m or > 2m)
        {
            ToastService.Show(UiStrings.Get("UiSpeechPreferenceInputError"));
            return;
        }
        await SavePreferencesAsync(saved => saved with { SpeechSpeed = (double)speed });
    }

    private async void OnSubtitleAudioChanged(object? sender, RoutedEventArgs e)
    {
        if (!autoSave)
            return;
        if (!TryReadWholeNumber(AudioPaddingInput, out var padding))
        {
            ToastService.Show(UiStrings.Get("UiSubtitleAudioPreferenceInputError"));
            return;
        }
        await SavePreferencesAsync(saved => saved with { AudioPaddingMs = padding });
    }

    internal static bool TryReadWholeNumber(NumericUpDown input, out int result)
    {
        result = 0;
        if (input.Value is not { } value || value < input.Minimum || value > input.Maximum || value != decimal.Truncate(value))
            return false;
        result = (int)value;
        return true;
    }

    private async Task<DesktopPreferences?> SavePreferencesAsync(Func<DesktopPreferences, DesktopPreferences> edit)
    {
        try
        {
            return await DesktopPreferences.UpdateAsync(edit, preferencesPath);
        }
        catch (Exception exception)
        {
            DesktopDiagnostics.Failure(UiStrings.Get("UiSavePreferencesFailed"), exception);
            ToastService.Show(UiStrings.Get("UiSavePreferencesFailed"));
            return null;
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
            ToastService.Show(string.Format(UiStrings.Get("UiSpeechCacheCleared"), removed));
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            ToastService.Show(string.Format(UiStrings.Get("UiSpeechCacheFailed"), UiStrings.ErrorDetail(exception)));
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
        var lines = new List<string>();
        var missing = false;
        if (!speechLoadFailed)
        {
            if (speechSettings?.Voices is { } voices)
                foreach (var (language, model) in voices.OrderBy(entry => entry.Key, StringComparer.OrdinalIgnoreCase))
                    lines.Add(ModelLine(language, model, ref missing));
            if (speechSettings?.Model is { } fallback && !string.IsNullOrWhiteSpace(fallback))
                lines.Add(ModelLine(UiStrings.Get("UiVoiceFallback"), fallback, ref missing));
        }
        VoicesRow.IsError = speechLoadFailed || missing;
        VoicesRow.Description = speechLoadFailed ? UiStrings.Get("UiVoiceSettingsUnavailable")
            : lines.Count == 0 ? UiStrings.Get("UiNoCurrentVoices") : string.Join(Environment.NewLine, lines);
    }

    private static string ModelLine(string label, string model, ref bool missing)
    {
        var path = model?.Trim() ?? "";
        var name = Path.GetFileNameWithoutExtension(path);
        if (LocalSpeechSettings.HasModelFiles(path))
            return $"{label} · {name}";
        missing = true;
        return $"{label} · {name} · {UiStrings.Get("UiVoiceFilesMissing")}";
    }
}
