using System.Globalization;

namespace NootBook.Cli.Commands;

/// <summary>Parsed <c>--name value</c> pairs for one command. Unknown, duplicate or valueless options are rejected.</summary>
internal sealed class CliOptions
{
    /// <summary>Help text printed by <c>--help</c>.</summary>
    public const string HelpText = """
        NootBook CLI — local subtitle alignment, audio extraction, and study package export
          build --source <srt> --source-lang <tag> --target <srt> --target-lang <tag> --work <directory> [--video <file>]
          resume --work <directory> [--package <file.pinpack>] [--ffmpeg <exe>] [--ffprobe <exe>]
          generate --source <srt> --source-lang <tag> --target <srt> --target-lang <tag> --out <notebook.json> [--media <file>]
        Options:
          --title <text> --kind <Movie|Series|Video|Course|Mixed>
          --source-offset-ms <integer> --target-offset-ms <integer>
          --audio-track <zero-based> --padding-ms <0..5000> --audio-format <opus|wav>
          --ffmpeg <exe> --ffprobe <exe> --alignment <review.json>
          --from <1-based> --to <inclusive> --package <file.pinpack>
        Language tags are BCP 47 (en, zh-Hant, ja, ko, fr, pt-BR...); any pair is allowed.
        UTF-8 SRT only. Copy alignment-review.json, edit it, then pass --alignment.
        Ctrl+C saves completed clips. Resume reads the stored request.
        generate also accepts --audio-dir <directory>; --work is preferred.
        """;

    private static readonly HashSet<string> KnownOptions =
    [
        "--source", "--source-lang", "--target", "--target-lang", "--work", "--out", "--video", "--media", "--title", "--kind",
        "--source-offset-ms", "--target-offset-ms", "--audio-track", "--padding-ms", "--audio-format",
        "--ffmpeg", "--ffprobe", "--alignment", "--from", "--to", "--package", "--audio-dir",
    ];

    private static readonly HashSet<string> ResumeOptions = ["--work", "--package", "--ffmpeg", "--ffprobe"];

    private readonly Dictionary<string, string> values;

    private CliOptions(string command, Dictionary<string, string> values)
    {
        Command = command;
        this.values = values;
    }

    /// <summary><c>build</c>, <c>resume</c> or <c>generate</c>.</summary>
    public string Command { get; }

    /// <summary>Parses command-line arguments.</summary>
    /// <exception cref="ArgumentException">The command or an option is invalid.</exception>
    public static CliOptions Parse(string[] args)
    {
        var command = args[0];
        if (command is not ("build" or "resume" or "generate"))
        {
            throw new ArgumentException("Unknown command. Use --help.");
        }

        var values = new Dictionary<string, string>(StringComparer.Ordinal);
        for (var i = 1; i < args.Length; i += 2)
        {
            if (!KnownOptions.Contains(args[i]))
            {
                throw new ArgumentException($"Unknown option {args[i]}.");
            }

            if (i + 1 >= args.Length || args[i + 1].StartsWith("--", StringComparison.Ordinal))
            {
                throw new ArgumentException($"Missing value for {args[i]}.");
            }

            if (!values.TryAdd(args[i], args[i + 1]))
            {
                throw new ArgumentException($"Duplicate option {args[i]}.");
            }
        }

        if (command == "resume" && values.Keys.Any(k => !ResumeOptions.Contains(k)))
        {
            throw new ArgumentException("resume accepts --work, --package, --ffmpeg and --ffprobe; use build to change inputs/settings.");
        }

        return new CliOptions(command, values);
    }

    /// <summary>True when the option was supplied.</summary>
    public bool Has(string key) => values.ContainsKey(key);

    /// <summary>Option value or <paramref name="fallback"/>.</summary>
    public string? Get(string key, string? fallback = null) => values.GetValueOrDefault(key, fallback!);

    /// <summary>Required option value.</summary>
    public string Required(string key) => values.TryGetValue(key, out var value) ? value : throw new ArgumentException($"Missing {key}.");

    /// <summary>Option as an absolute path, or null.</summary>
    public string? FullPath(string key) => values.TryGetValue(key, out var value) ? Path.GetFullPath(value) : null;

    /// <summary>Optional invariant-culture integer.</summary>
    public int? Number(string key) => values.TryGetValue(key, out var value)
        ? int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var number)
            ? number
            : throw new ArgumentException($"Invalid integer for {key}.")
        : null;

    /// <summary>Optional case-insensitive enum value.</summary>
    public TEnum? Enum<TEnum>(string key)
        where TEnum : struct, System.Enum => values.TryGetValue(key, out var value)
        ? System.Enum.TryParse<TEnum>(value, ignoreCase: true, out var parsed) && System.Enum.IsDefined(parsed)
            ? parsed
            : throw new ArgumentException($"Invalid value for {key}: {value}.")
        : null;
}
