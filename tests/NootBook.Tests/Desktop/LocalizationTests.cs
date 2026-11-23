using System.Text.Json;
using System.Text.RegularExpressions;
using NootBook.Desktop.Services;

namespace NootBook.Tests.Desktop;

public sealed partial class LocalizationTests
{
    [Fact]
    public void Apply_SwitchesResourceLabelsAndMessageTemplates()
    {
        var app = new Avalonia.Application();
        UiStrings.Apply(app, "en");

        Assert.Equal("Cancel", app.Resources["UiCancel"]);
        Assert.Equal("Confirmed 3 dialogues.", string.Format((string)app.Resources["UiDialoguesVerified"]!, 3));

        UiStrings.Apply(app, "zh-Hant");

        Assert.Equal("取消", app.Resources["UiCancel"]);
        Assert.Equal("已確認 3 句台詞。", string.Format((string)app.Resources["UiDialoguesVerified"]!, 3));
    }

    [Fact]
    public void Languages_DefineTheSameKeys()
    {
        Assert.Equal(Keys("zh-Hant").Order(), Keys("en").Order());
    }

    [Fact]
    public void Source_ReferencesOnlyDefinedKeys()
    {
        var defined = Keys("zh-Hant").ToHashSet(StringComparer.Ordinal);
        var desktop = Path.Combine(RepositoryRoot(), "src", "NootBook.Desktop");
        var missing = Directory.EnumerateFiles(desktop, "*.*", SearchOption.AllDirectories)
            .Where(path => path.EndsWith(".cs", StringComparison.Ordinal) || path.EndsWith(".axaml", StringComparison.Ordinal))
            .Where(path => !path.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.Ordinal))
            .SelectMany(path => KeyReference().Matches(File.ReadAllText(path)).Select(match => match.Groups["key"].Value))
            .Where(key => !defined.Contains(key))
            .Distinct()
            .ToArray();

        Assert.Empty(missing);
    }

    private static IEnumerable<string> Keys(string language)
    {
        using var stream = typeof(UiStrings).Assembly.GetManifestResourceStream($"NootBook.Desktop.Localization.{language}.json")!;
        using var json = JsonDocument.Parse(stream);
        return json.RootElement.EnumerateObject().Select(property => property.Name).ToArray();
    }

    private static string RepositoryRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "NootBook.slnx")))
            directory = directory.Parent;
        return directory?.FullName ?? throw new DirectoryNotFoundException("Repository root not found.");
    }

    [GeneratedRegex("(?:\"|DynamicResource )(?<key>Ui[A-Z][A-Za-z0-9]+)\\b(?!\" *\\+)")]
    private static partial Regex KeyReference();
}
