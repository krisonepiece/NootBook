using NootBook.Domain.Media;

namespace NootBook.Domain.Notebooks;

/// <summary>Optional details used to display a film or organize an episode or lesson within a series or course.</summary>
/// <param name="GroupId">Stable series or course identifier.</param>
/// <param name="GroupName">Display name of the series or course.</param>
/// <param name="SectionNumber">Season or chapter number. Season zero denotes specials.</param>
/// <param name="ItemNumber">Episode or lesson number.</param>
/// <param name="SectionTitle">Optional course chapter title.</param>
/// <param name="ReleaseYear">Optional film release year.</param>
public sealed record NotebookMediaDetails(Guid? GroupId = null, string? GroupName = null, int? SectionNumber = null,
    int? ItemNumber = null, string? SectionTitle = null, int? ReleaseYear = null)
{
    /// <summary>Validates the details for this kind and removes fields that do not apply.</summary>
    public static NotebookMediaDetails? Normalize(MediaKind kind, NotebookMediaDetails? details)
    {
        if (details is null)
            return null;

        if (kind == MediaKind.Movie)
        {
            if (details.ReleaseYear is < 1 or > 9999)
                throw new ArgumentOutOfRangeException(nameof(ReleaseYear), "A release year must be from 1 to 9999.");
            return details.ReleaseYear is { } year ? new(ReleaseYear: year) : null;
        }

        if (kind is not (MediaKind.Series or MediaKind.Course))
            return null;

        var groupName = TrimToNull(details.GroupName);
        if (details.GroupId == Guid.Empty || (details.GroupId is null) != (groupName is null))
            throw new ArgumentException("A series or course must have both a group identifier and a name.");
        if (details.SectionNumber < (kind == MediaKind.Series ? 0 : 1))
            throw new ArgumentOutOfRangeException(nameof(SectionNumber), "Season or chapter number is out of range.");
        if (details.ItemNumber is < 1)
            throw new ArgumentOutOfRangeException(nameof(ItemNumber), "Episode or lesson number must be positive.");

        var sectionTitle = kind == MediaKind.Course ? TrimToNull(details.SectionTitle) : null;
        return details.GroupId is null && details.SectionNumber is null && details.ItemNumber is null && sectionTitle is null
            ? null
            : new(details.GroupId, groupName, details.SectionNumber, details.ItemNumber, sectionTitle);
    }

    private static string? TrimToNull(string? text) => string.IsNullOrWhiteSpace(text) ? null : text.Trim();
}
