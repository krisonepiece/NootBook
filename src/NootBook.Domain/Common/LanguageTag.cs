using System.Text.RegularExpressions;

namespace NootBook.Domain.Common;

/// <summary>
/// BCP 47 language tags (e.g. <c>en</c>, <c>zh-Hant</c>, <c>ja</c>, <c>pt-BR</c>). Any language pair is allowed;
/// tags are validated for shape and normalized to canonical casing so equal languages compare equal.
/// </summary>
public static partial class LanguageTag
{
    /// <summary>Validates and normalizes a tag: language lower-case, script title-case, region upper-case.</summary>
    /// <exception cref="ArgumentException">The value is not a well-formed BCP 47 tag.</exception>
    public static string Normalize(string? tag)
    {
        if (string.IsNullOrWhiteSpace(tag) || !Shape().IsMatch(tag.Trim()))
        {
            throw new ArgumentException($"'{tag}' is not a BCP 47 language tag (e.g. en, zh-Hant, ja, pt-BR).", nameof(tag));
        }

        var parts = tag.Trim().Split('-');
        for (var i = 0; i < parts.Length; i++)
        {
            parts[i] = (i, parts[i].Length) switch
            {
                (0, _) => parts[i].ToLowerInvariant(),
                (_, 4) when char.IsLetter(parts[i][0]) => char.ToUpperInvariant(parts[i][0]) + parts[i][1..].ToLowerInvariant(),
                (_, 2) => parts[i].ToUpperInvariant(),
                _ => parts[i].ToLowerInvariant(),
            };
        }

        return string.Join('-', parts);
    }

    [GeneratedRegex(@"^[A-Za-z]{2,3}(-[A-Za-z]{4})?(-([A-Za-z]{2}|\d{3}))?(-([A-Za-z0-9]{5,8}|\d[A-Za-z0-9]{3}))*$")]
    private static partial Regex Shape();
}
