using Avalonia.Media;
using NootBook.Desktop.Services;

namespace NootBook.Tests.Desktop;

public sealed class AccentPaletteTests
{
    [Theory]
    [InlineData("#C0392B", 5.44)]
    [InlineData("#A93226", 6.6)]
    [InlineData("#000000", 21)]
    [InlineData("#FFFFFF", 1)]
    public void ContrastWithWhite_MatchesWcag(string hex, double expected)
    {
        Assert.Equal(expected, AccentPalette.ContrastWithWhite(Color.Parse(hex)), 1);
    }

    [Fact]
    public void Presets_AllKeepWhiteTextReadable()
    {
        Assert.Equal(5, AccentPalette.Presets.Count);
        Assert.Equal(AccentPalette.DefaultHex, AccentPalette.Presets[0].Hex);
        Assert.All(AccentPalette.Presets, preset => Assert.True(AccentPalette.Validate(preset.Hex, out _, out _), preset.Hex));
    }

    [Theory]
    [InlineData("#FFD700")]
    [InlineData("#5BA8E8")]
    [InlineData("#E8B04A")]
    public void Validate_RejectsLightColorsWithReason(string hex)
    {
        Assert.False(AccentPalette.Validate(hex, out _, out var reason));
        Assert.Contains("4.5", reason);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("C0392B")]
    [InlineData("#C0392")]
    [InlineData("#GG392B")]
    public void Validate_RejectsMalformedColors(string? hex)
    {
        Assert.False(AccentPalette.Validate(hex, out _, out var reason));
        Assert.False(string.IsNullOrEmpty(reason));
    }

    [Fact]
    public void Derive_UsesDesignTokensForTheDefault()
    {
        var accent = Color.Parse(AccentPalette.DefaultHex);
        var dark = AccentPalette.Derive(accent, dark: true);
        var light = AccentPalette.Derive(accent, dark: false);

        Assert.Equal(Color.Parse("#A93226"), dark.Hover);
        Assert.Equal(Color.Parse("#FF7A6B"), dark.Text);
        Assert.Equal(Color.Parse("#A93226"), light.Text);
        Assert.Equal(Color.FromArgb(51, 0xC0, 0x39, 0x2B), dark.Soft);
        Assert.Equal(Color.FromArgb(26, 0xC0, 0x39, 0x2B), light.Soft);
    }

    [Fact]
    public void Derive_CustomColorFollowsPrototypeMixing()
    {
        var blue = Color.Parse("#2563A8");
        var dark = AccentPalette.Derive(blue, dark: true);
        var light = AccentPalette.Derive(blue, dark: false);

        Assert.Equal(blue, dark.Accent);
        Assert.Equal(Color.Parse("#205590"), dark.Hover);
        Assert.Equal(Color.Parse("#81A5CD"), dark.Text);
        Assert.Equal(Color.Parse("#215794"), light.Text);
        Assert.Equal(26, light.Soft.A);
        Assert.Equal(140, dark.Line.A);
        Assert.True(AccentPalette.ContrastWithWhite(dark.Hover) > AccentPalette.ContrastWithWhite(blue));
    }

    [Fact]
    public void Preferences_ReplaceLegacyAndUnreadableAccents()
    {
        var root = Path.Combine(Path.GetTempPath(), "nootbook-accent-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            var path = Path.Combine(root, "desktop-settings.json");
            foreach (var (saved, expected) in new[] { ("#AD3D2B", "#C0392B"), ("#FFFF00", "#C0392B"), ("#2F7D4F", "#2F7D4F") })
            {
                File.WriteAllText(path, $$"""{"accent":"{{saved}}"}""");
                Assert.Equal(expected, DesktopPreferences.Load(path).Accent);
            }
        }
        finally { Directory.Delete(root, recursive: true); }
    }
}
