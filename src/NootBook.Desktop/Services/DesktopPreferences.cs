using System.Globalization;
using System.Text.Json;
using Avalonia.Media;
using Avalonia.Styling;
using NootBook.Application.Common;
using NootBook.Application.Notebooks.BuildNotebook;
using NootBook.Infrastructure.Persistence;

namespace NootBook.Desktop.Services;

internal sealed record DesktopPreferences(string Language = "zh-Hant", string Theme = "system", string Accent = DesktopPreferences.DefaultAccent)
{
    internal const string DefaultAccent = AccentPalette.DefaultHex;

    internal static IReadOnlyList<double> PlaybackRates { get; } = [0.75, 1, 1.25, 1.5, 2];
    internal static IReadOnlyList<int> SentencePlayCounts { get; } = [0, 2, 3, 5];
    private static readonly SemaphoreSlim SaveGate = new(1);
    // Earlier default accents; users who never changed them move to the redesign's red.
    private static readonly HashSet<string> LegacyAccents = new(["#3155EF", "#AD3D2B"], StringComparer.OrdinalIgnoreCase);

    public double VideoSpeed { get; init; } = 1;
    public int SubtitleSize { get; init; } = 16;
    public int SentencePlayCount { get; init; }
    public int FollowPauseSeconds { get; init; }
    public double SpeechSpeed { get; init; } = 1;
    public int AudioPaddingMs { get; init; } = BuildNotebookRequest.DefaultPaddingMs;
    public int AlignmentWindowSeconds { get; init; } = 5;
    public bool CheckUpdatesOnStartup { get; init; } = true;

    internal static string Path { get; } = LocalApplicationStorage.GetPath("desktop-settings.json");

    internal static DesktopPreferences Load(string? path = null)
    {
        path ??= Path;
        try
        {
            var saved = File.Exists(path)
                ? JsonSerializer.Deserialize<DesktopPreferences>(File.ReadAllText(path), JsonFile.Options) : null;
            return saved?.Normalize() ?? new();
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or JsonException)
        {
            DesktopDiagnostics.Failure("Could not read desktop preferences.", exception);
            return new();
        }
    }

    internal static async Task<DesktopPreferences> UpdateAsync(Func<DesktopPreferences, DesktopPreferences> edit, string? path = null)
    {
        path ??= Path;
        await SaveGate.WaitAsync();
        try
        {
            var updated = edit(Load(path)).Normalize();
            await JsonFile.WriteAtomicAsync(path, updated);
            return updated;
        }
        finally { SaveGate.Release(); }
    }

    private DesktopPreferences Normalize() => this with
    {
        Accent = LegacyAccents.Contains(Accent) || !AccentPalette.Validate(Accent, out _, out _) ? DefaultAccent : Accent,
        VideoSpeed = PlaybackRates.Contains(VideoSpeed) ? VideoSpeed : 1,
        SubtitleSize = SubtitleSize is >= 12 and <= 28 ? SubtitleSize : 16,
        SentencePlayCount = SentencePlayCounts.Contains(SentencePlayCount) ? SentencePlayCount : 0,
        FollowPauseSeconds = FollowPauseSeconds is >= 0 and <= 5 ? FollowPauseSeconds : 0,
        SpeechSpeed = SpeechSpeed is >= 0.5 and <= 2 ? SpeechSpeed : 1,
        AudioPaddingMs = AudioPaddingMs is >= 0 and <= BuildNotebookRequest.MaxPaddingMs ? AudioPaddingMs : BuildNotebookRequest.DefaultPaddingMs,
        AlignmentWindowSeconds = AlignmentWindowSeconds is >= 1 and <= 30 ? AlignmentWindowSeconds : 5,
    };

    internal void Apply(Avalonia.Application app)
    {
        UiStrings.Apply(app, Language);
        app.RequestedThemeVariant = Theme switch { "light" => ThemeVariant.Light, "dark" => ThemeVariant.Dark, _ => ThemeVariant.Default };
        AccentPalette.Apply(app, TryReadAccent(Accent, out var color) ? color : Color.Parse(DefaultAccent));
    }

    internal static bool TryReadAccent(string? value, out Color color)
    {
        color = default;
        if (value is not { Length: 7 } || value[0] != '#' ||
            !uint.TryParse(value.AsSpan(1), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out var rgb))
            return false;
        color = Color.FromUInt32(0xff000000 | rgb);
        return true;
    }
}

internal static class UiStrings
{
    private static readonly Dictionary<string, string> TraditionalChinese = Load("zh-Hant");
    private static readonly Dictionary<string, string> English = Load("en");

    internal static void Apply(Avalonia.Application app, string language)
    {
        var translations = language == "en" ? English : TraditionalChinese;
        foreach (var (key, fallback) in TraditionalChinese)
            app.Resources[key] = translations.GetValueOrDefault(key, fallback);
    }

    internal static string Get(string key) => Avalonia.Application.Current?.Resources.TryGetResource(key, null, out var value) == true
        && value is string label ? label : TraditionalChinese.GetValueOrDefault(key, key);

    internal static string GetEnglish(string key) => English.GetValueOrDefault(key, key);

    internal static string ErrorDetail(Exception exception) =>
        exception switch
        {
            UiException localized => localized.LocalizedMessage,
            NootBook.Package.Sqlite.LearningDataCorruptException => Get("UiLearningDataCorrupt"),
            _ => exception.Message,
        };

    /// <summary>Explains a failure of a call that only uses the private learning data.</summary>
    internal static string LearningErrorDetail(Exception exception) =>
        NootBook.Package.Sqlite.SqliteLearningStore.IsCorruption(exception) ? Get("UiLearningDataCorrupt") : ErrorDetail(exception);

    /// <summary>Explains why downloading or installing a tool, model or voice failed.</summary>
    internal static string DownloadFailureReason(Exception exception) => exception switch
    {
        UiException => ErrorDetail(exception),
        // HttpClient reports its own time limit as a cancellation.
        TimeoutException or OperationCanceledException { InnerException: TimeoutException } => Get("UiInstallReasonStalled"),
        HttpRequestException => Get("UiInstallReasonNetwork"),
        InvalidDataException => Get("UiInstallReasonVerification"),
        UnauthorizedAccessException or IOException => Get("UiInstallReasonFileAccess"),
        _ => string.Format(CultureInfo.CurrentCulture, Get("UiInstallReasonOther"), ErrorDetail(exception))
    };

    private static Dictionary<string, string> Load(string language)
    {
        using var stream = typeof(UiStrings).Assembly.GetManifestResourceStream($"NootBook.Desktop.Localization.{language}.json")
            ?? throw new InvalidOperationException($"Missing UI locale {language}.");
        return JsonSerializer.Deserialize<Dictionary<string, string>>(stream) ?? new();
    }
}
