namespace NootBook.Application.Media;

/// <summary>Proposed roles for a set of dropped files: one video, the original subtitles and the translation.</summary>
/// <param name="Video">The only video among the files, if exactly one.</param>
/// <param name="Original">Subtitles chosen as the original, when the choice is unambiguous.</param>
/// <param name="Translation">Subtitles chosen as the translation, when the choice is unambiguous.</param>
/// <param name="Videos">Every video file.</param>
/// <param name="Originals">Subtitle files that can serve as the original.</param>
/// <param name="Translations">Subtitle files that can serve as the translation.</param>
/// <param name="Unsupported">Files that are neither video nor supported subtitles.</param>
public sealed record MaterialPairing(string? Video, string? Original, string? Translation,
    string[] Videos, string[] Originals, string[] Translations, string[] Unsupported)
{
    /// <summary>File patterns recognized as video.</summary>
    public static readonly string[] VideoPatterns = ["*.mp4", "*.mkv", "*.mov", "*.avi", "*.webm", "*.m4v",
        "*.wmv", "*.ts", "*.mpg"];
    /// <summary>File patterns recognized as subtitles.</summary>
    public static readonly string[] SubtitlePatterns = ["*.srt", "*.vtt"];

    /// <summary>Pairs files by the video's name and language suffixes such as <c>.en</c> or <c>.zh-Hant</c>.</summary>
    public static MaterialPairing Create(IEnumerable<string> paths, string sourceLanguage, string targetLanguage, string? existingVideo = null)
    {
        var comparer = OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;
        var files = paths.Distinct(comparer).ToArray();
        var videos = files.Where(IsVideo).ToArray();
        var subtitles = files.Where(path => HasExtension(path, SubtitlePatterns)).ToArray();
        var video = videos.Length == 1 ? videos[0] : null;
        var name = Path.GetFileNameWithoutExtension(video ?? existingVideo);
        string[] compatible = name is null ? subtitles : subtitles.Where(path =>
        {
            var stem = Path.GetFileNameWithoutExtension(path);
            return stem.Equals(name, StringComparison.OrdinalIgnoreCase) ||
                stem.Length > name.Length && stem.StartsWith(name, StringComparison.OrdinalIgnoreCase) && IsSeparator(stem[name.Length]);
        }).ToArray();
        var candidates = compatible.Length > 0 ? compatible : subtitles;

        string[] ForLanguage(string language)
        {
            if (string.IsNullOrWhiteSpace(language))
                return [];
            var names = candidates.Select(path => (Path: path, Language: Suffix(path, name, sourceLanguage, targetLanguage))).ToArray();
            var exact = names.Where(item => string.Equals(Normalize(item.Language), Normalize(language), StringComparison.OrdinalIgnoreCase))
                .Select(item => item.Path).ToArray();
            if (exact.Length > 0 || language.StartsWith("zh-", StringComparison.OrdinalIgnoreCase))
                return exact;
            var primary = language.Split('-')[0];
            return names.Where(item => string.Equals(item.Language?.Split('-')[0], primary, StringComparison.OrdinalIgnoreCase))
                .Select(item => item.Path).ToArray();
        }

        var originals = ForLanguage(sourceLanguage);
        var translations = ForLanguage(targetLanguage);
        var canAutoPair = name is null || compatible.Length > 0;
        var translation = canAutoPair && translations is [var singleTranslation] && !originals.Contains(singleTranslation, comparer) ? singleTranslation : null;
        var unnamed = candidates.Where(path => Suffix(path, name, sourceLanguage, targetLanguage) is null).ToArray();
        var original = !canAutoPair ? null : originals is [var singleOriginal] ? singleOriginal :
            originals.Length == 0 && unnamed is [var onlyOriginal] && !comparer.Equals(onlyOriginal, translation) ? onlyOriginal : null;
        return new(video, original, translation, videos, originals.Length > 0 ? originals : candidates.Where(path => !comparer.Equals(path, translation)).ToArray(),
            translations.Length > 0 ? translations : candidates.Where(path => !comparer.Equals(path, original)).ToArray(),
            files.Except(videos, comparer).Except(subtitles, comparer).ToArray());
    }

    private static string? Suffix(string path, string? videoName, string source, string target)
    {
        var stem = Path.GetFileNameWithoutExtension(path);
        if (videoName is not null && stem.StartsWith(videoName, StringComparison.OrdinalIgnoreCase))
        {
            if (stem.Length == videoName.Length)
                return null;
            if (IsSeparator(stem[videoName.Length]))
                return stem[(videoName.Length + 1)..].Replace('_', '-');
        }
        return new[] { source, target }.Where(language => !string.IsNullOrWhiteSpace(language))
            .SelectMany(language => new[] { language, language.Split('-')[0] }).Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderByDescending(language => language.Length)
            .FirstOrDefault(language => stem.Length > language.Length && IsSeparator(stem[^(language.Length + 1)]) &&
                stem.EndsWith(language, StringComparison.OrdinalIgnoreCase));
    }

    private static bool IsSeparator(char c) => c is '.' or '_' or '-';

    /// <summary>Whether the path has a recognized video extension.</summary>
    public static bool IsVideo(string path) => HasExtension(path, VideoPatterns);

    private static string? Normalize(string? language) => language?.ToLowerInvariant() switch
    {
        "zh-tw" or "zh-hk" or "zh-mo" or "zh-hant-tw" or "zh-hant-hk" or "zh-hant-mo" => "zh-hant",
        "zh-cn" or "zh-sg" or "zh-hans-cn" or "zh-hans-sg" => "zh-hans",
        var tag => tag,
    };

    private static bool HasExtension(string path, string[] patterns) =>
        patterns.Contains("*" + Path.GetExtension(path), StringComparer.OrdinalIgnoreCase);
}
