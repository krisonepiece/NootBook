using System.Globalization;
using System.Text.RegularExpressions;

namespace NootBook.Application.Media;

/// <summary>One episode found among dropped files, with its proposed video and subtitle pairing.</summary>
/// <param name="Title">Episode title derived from the file name.</param>
/// <param name="Season">Season number, when the file name contains one.</param>
/// <param name="Episode">Episode number, when the file name contains one.</param>
/// <param name="Materials">Proposed video, original and translation files.</param>
/// <param name="Subtitles">Every subtitle file that belongs to this episode.</param>
public sealed record SeriesBatchCandidate(string Title, int? Season, int? Episode, MaterialPairing Materials, string[] Subtitles);

/// <summary>Groups many episode files into per-episode candidates by season and episode number.</summary>
public static partial class SeriesBatchPairing
{
    /// <summary>Groups supported video and subtitle files by episode and pairs each group's materials.</summary>
    public static IReadOnlyList<SeriesBatchCandidate> Create(IEnumerable<string> paths, string sourceLanguage, string targetLanguage)
    {
        var supported = paths.Where(path => MaterialPairing.IsVideo(path) ||
            MaterialPairing.SubtitlePatterns.Contains("*" + Path.GetExtension(path), StringComparer.OrdinalIgnoreCase))
            .Distinct(OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal);
        return supported.GroupBy(path => Identify(path, sourceLanguage, targetLanguage).Key, StringComparer.OrdinalIgnoreCase)
            .Select(group =>
            {
                var files = group.ToArray();
                var videos = files.Where(MaterialPairing.IsVideo).ToArray();
                var subtitles = files.Where(path => !MaterialPairing.IsVideo(path)).ToArray();
                var sample = videos.FirstOrDefault() ?? files[0];
                var identity = Identify(sample, sourceLanguage, targetLanguage);
                var materials = MaterialPairing.Create(subtitles, sourceLanguage, targetLanguage) with
                {
                    Video = videos.Length == 1 ? videos[0] : null,
                    Videos = videos,
                };
                return new SeriesBatchCandidate(identity.Title, identity.Season, identity.Episode, materials, subtitles);
            })
            .OrderBy(item => item.Season is null || item.Episode is null)
            .ThenBy(item => item.Season)
            .ThenBy(item => item.Episode)
            .ThenBy(item => item.Title, StringComparer.CurrentCultureIgnoreCase)
            .ToArray();
    }

    private static (string Key, string Title, int? Season, int? Episode) Identify(string path, string sourceLanguage, string targetLanguage)
    {
        var stem = Path.GetFileNameWithoutExtension(path);
        var title = MaterialPairing.IsVideo(path) ? stem : RemoveLanguageSuffix(stem, sourceLanguage, targetLanguage);
        var match = SeriesNumber().Match(title);
        if (match.Success &&
            int.TryParse(match.Groups["season"].Value, CultureInfo.InvariantCulture, out var season) &&
            int.TryParse(match.Groups["episode"].Value, CultureInfo.InvariantCulture, out var episode) && episode > 0)
        {
            var prefix = Delimiters().Replace(title[..match.Index], " ").Trim();
            var itemTitle = title[(match.Index + match.Length)..].Trim(' ', '.', '_', '-');
            return ($"numbered:{prefix}:{season}:{episode}", itemTitle.Length == 0 ? title : itemTitle, season, episode);
        }
        return ($"unnumbered:{title}", title, null, null);
    }

    private static string RemoveLanguageSuffix(string stem, string sourceLanguage, string targetLanguage)
    {
        var tags = new[] { sourceLanguage, targetLanguage, "zh-Hant", "zh-Hans", "zh-TW", "zh-HK", "zh-CN", "zh-SG" }
            .SelectMany(tag => new[] { tag, tag.Replace('-', '_'), tag.Split('-')[0] })
            .Distinct(StringComparer.OrdinalIgnoreCase).OrderByDescending(tag => tag.Length);
        foreach (var tag in tags)
        {
            if (stem.Length > tag.Length + 1 && stem.EndsWith(tag, StringComparison.OrdinalIgnoreCase)
                && stem[^(tag.Length + 1)] is '.' or '_' or '-')
                return stem[..^(tag.Length + 1)];
        }
        return stem;
    }

    [GeneratedRegex(@"(?<![\p{L}\p{N}])(?:S(?<season>[0-9]{1,4})[ ._-]*E(?<episode>[0-9]{1,4})|(?<season>[0-9]{1,3})x(?<episode>[0-9]{1,4}))(?![0-9])",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex SeriesNumber();

    [GeneratedRegex(@"[ ._-]+")]
    private static partial Regex Delimiters();
}
