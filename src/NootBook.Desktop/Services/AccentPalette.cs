using System.Globalization;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Styling;
using Avalonia.Themes.Fluent;

namespace NootBook.Desktop.Services;

/// <summary>The accent shades one theme variant needs (design §2.2).</summary>
internal sealed record AccentShades(Color Accent, Color Hover, Color Text, Color Soft, Color Line);

/// <summary>
/// User accent color: presets, WCAG validation, derived shades, and runtime application to the app resources.
/// </summary>
internal static class AccentPalette
{
    /// <summary>Design default (NootBook red).</summary>
    internal const string DefaultHex = "#C0392B";

    /// <summary>Minimum contrast of white text on the accent (WCAG AA for body text).</summary>
    internal const double MinimumContrast = 4.5;

    /// <summary>The five preset swatches shown in settings: hex color and localized label key.</summary>
    internal static IReadOnlyList<(string Hex, string LabelKey)> Presets { get; } =
    [
        ("#C0392B", "UiAccentRed"),
        ("#2563A8", "UiAccentBlue"),
        ("#2F7D4F", "UiAccentGreen"),
        ("#6B46C1", "UiAccentPurple"),
        ("#9A5B00", "UiAccentAmber"),
    ];

    /// <summary>Parses <c>#RRGGBB</c> and checks that white text stays readable on it.</summary>
    /// <param name="hex">Color typed or picked by the user.</param>
    /// <param name="color">The parsed color when valid.</param>
    /// <param name="reason">Localized explanation when the color is rejected.</param>
    internal static bool Validate(string? hex, out Color color, out string? reason)
    {
        reason = null;
        if (!DesktopPreferences.TryReadAccent(hex?.Trim(), out color))
        {
            reason = UiStrings.Get("UiInvalidAccent");
            return false;
        }
        var contrast = ContrastWithWhite(color);
        if (contrast >= MinimumContrast)
            return true;
        reason = string.Format(CultureInfo.CurrentCulture, UiStrings.Get("UiAccentLowContrast"),
            Math.Floor(contrast * 10) / 10, MinimumContrast);
        return false;
    }

    /// <summary>
    /// Validates, applies to the running app and saves the accent. Returns false (with a reason) without changing anything
    /// when the color is malformed or white text on it would fall below 4.5:1.
    /// </summary>
    internal static bool TryApply(string? hex, out string? reason, string? preferencesPath = null)
    {
        if (!Validate(hex, out var color, out reason))
            return false;
        if (Avalonia.Application.Current is { } app)
            Apply(app, color);
        var normalized = Format(color);
        _ = SaveAsync(normalized, preferencesPath);
        return true;
    }

    private static async Task SaveAsync(string hex, string? path)
    {
        try
        {
            await DesktopPreferences.UpdateAsync(saved => saved with { Accent = hex }, path);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            DesktopDiagnostics.Failure("Could not save the accent color.", exception);
        }
    }

    /// <summary>WCAG 2.x relative luminance.</summary>
    internal static double RelativeLuminance(Color color)
    {
        static double Channel(byte value)
        {
            var c = value / 255.0;
            return c <= 0.03928 ? c / 12.92 : Math.Pow((c + 0.055) / 1.055, 2.4);
        }
        return 0.2126 * Channel(color.R) + 0.7152 * Channel(color.G) + 0.0722 * Channel(color.B);
    }

    /// <summary>Contrast ratio of white text on <paramref name="color"/>.</summary>
    internal static double ContrastWithWhite(Color color) => 1.05 / (RelativeLuminance(color) + 0.05);

    /// <summary>
    /// Shades for one theme. The design default uses the exact tokens from design §2.2; other colors are derived the
    /// same way as the prototype (hover = 14% toward black, text = 42% toward white in dark / 12% toward black in light).
    /// </summary>
    internal static AccentShades Derive(Color accent, bool dark)
    {
        accent = Color.FromRgb(accent.R, accent.G, accent.B);
        if (Format(accent) == DefaultHex)
            return dark
                ? new(accent, Color.Parse("#A93226"), Color.Parse("#FF7A6B"), WithAlpha(accent, 0.20), Color.Parse("#8CFF7A6B"))
                : new(accent, Color.Parse("#A93226"), Color.Parse("#A93226"), WithAlpha(accent, 0.10), Color.Parse("#73A93226"));
        var hover = Mix(accent, Colors.Black, 0.14);
        var text = dark ? Mix(accent, Colors.White, 0.42) : Mix(accent, Colors.Black, 0.12);
        return new(accent, hover, text, WithAlpha(accent, dark ? 0.20 : 0.10), WithAlpha(text, dark ? 0.55 : 0.45));
    }

    /// <summary>Updates every accent brush in place so all DynamicResource users and aliases follow immediately.</summary>
    internal static void Apply(Avalonia.Application app, Color accent)
    {
        var light = Derive(accent, dark: false);
        SetBrush(app.Resources, "AccentBrush", light.Accent);
        SetBrush(app.Resources, "AccentHoverBrush", light.Hover);
        foreach (var (variant, dark) in new[] { (ThemeVariant.Light, false), (ThemeVariant.Dark, true) })
        {
            if (!app.Resources.ThemeDictionaries.TryGetValue(variant, out var provider) || provider is not IResourceDictionary dictionary)
                continue;
            var shades = Derive(accent, dark);
            SetBrush(dictionary, "AccentTextBrush", shades.Text);
            SetBrush(dictionary, "AccentSoftBrush", shades.Soft);
            SetBrush(dictionary, "AccentLineBrush", shades.Line);
        }
        if (app.Styles.OfType<FluentTheme>().FirstOrDefault() is { } fluent)
            foreach (var palette in fluent.Palettes.Values)
                palette.Accent = light.Accent;
    }

    internal static string Format(Color color) => $"#{color.R:X2}{color.G:X2}{color.B:X2}";

    private static void SetBrush(IResourceDictionary dictionary, string key, Color color)
    {
        if (dictionary.TryGetValue(key, out var existing) && existing is SolidColorBrush brush)
            brush.Color = color;
        else
            dictionary[key] = new SolidColorBrush(color);
    }

    private static Color Mix(Color from, Color to, double amount) => Color.FromRgb(
        (byte)Math.Round(from.R + (to.R - from.R) * amount),
        (byte)Math.Round(from.G + (to.G - from.G) * amount),
        (byte)Math.Round(from.B + (to.B - from.B) * amount));

    private static Color WithAlpha(Color color, double alpha) =>
        Color.FromArgb((byte)Math.Round(alpha * 255), color.R, color.G, color.B);
}
