using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using NootBook.Application.Library;
using NootBook.Desktop.Services;
using NootBook.Domain.Media;
using NootBook.Domain.Notebooks;
using NootBook.Package.Sqlite;

namespace NootBook.Desktop.ViewModels;

/// <summary>A series or course and its locally available notebook members.</summary>
public partial class NotebookGroupViewModel : ViewModelBase
{
    internal NotebookGroupViewModel(Guid id, MediaKind kind, string title, string? coverPath,
        IReadOnlyList<NotebookGroupMember> members, Func<LibraryEntry, Task> resume, Action add)
    {
        Id = id;
        Kind = kind;
        Title = title;
        CoverPath = coverPath;
        Members = members;
        Sections = [new(null, UiStrings.Get(IsSeries ? "UiMediaAllSeasons" : "UiMediaAllChapters"), true),
            .. members.GroupBy(member => member.Entry.MediaDetails?.SectionNumber)
                .Select(section =>
                {
                    var heading = SectionLabel(kind, section.Key);
                    var chapter = section.Select(row => row.Entry.MediaDetails?.SectionTitle).FirstOrDefault(name => name is not null);
                    return new NotebookGroupSection(section.Key, chapter is null ? heading : $"{heading} · {chapter}");
                })];
        SelectedSection = Sections[0];
        SuggestedMember = members.Where(member => member.Progress?.HasActivity == true && member.Progress.IsCompleted == false)
            .OrderByDescending(member => member.Progress!.LastStudiedAt ?? member.Entry.LastOpenedAt).FirstOrDefault()
            ?? members.FirstOrDefault(member => member.Progress?.IsCompleted != true);
        ResumeCommand = new AsyncRelayCommand(() => SuggestedMember is { } row ? resume(row.Entry) : Task.CompletedTask,
            () => SuggestedMember is not null);
        AddMemberCommand = new RelayCommand(add);
    }

    internal Guid Id { get; }
    internal MediaKind Kind { get; }
    internal IReadOnlyList<NotebookGroupMember> Members { get; }
    internal NotebookGroupMember? SuggestedMember { get; }
    internal bool IsSeries => Kind == MediaKind.Series;

    /// <summary>Group display name.</summary>
    public string Title { get; }
    /// <summary>Cover of the most recently opened member with a cover.</summary>
    public string? CoverPath { get; }
    /// <summary>Completion among the available local members.</summary>
    public string ProgressLabel => string.Format(UiStrings.Get(IsSeries ? "UiMediaSeriesProgress" : "UiMediaCourseProgress"),
        Members.Count(member => member.Progress?.IsCompleted == true), Members.Count);
    /// <summary>Subtitle for the suggested member.</summary>
    public string? ResumeLabel => SuggestedMember is { } row ? $"{row.PositionLabel} · {row.Entry.Title} · {row.ProgressLabel}" : null;
    /// <summary>The member the banner suggests studying next.</summary>
    public NotebookGroupMember? NextMember => SuggestedMember;
    /// <summary>Banner text: "下一集要學：第 1 季 · 第 2 集 · Title".</summary>
    public string? NextLabel => SuggestedMember is { } row
        ? string.Format(UiStrings.Get(IsSeries ? "UiMediaUpNextEpisode" : "UiMediaUpNextUnit"), row.Entry.Title)
        : null;
    /// <summary>Position, length and status of the suggested member.</summary>
    public string? NextDetail => SuggestedMember is { } row ? $"{row.PositionLabel} · {row.ProgressLabel}" : null;
    /// <summary>Kind, completion and total length: "影集 · 已學完 1／3 集 · 共 2 小時 10 分".</summary>
    public string SummaryLabel
    {
        get
        {
            var total = DurationLabel.For(Members.Sum(member => member.Entry.DurationMs ?? 0));
            var summary = $"{NotebookKindLabel.For(Kind)} · {ProgressLabel}";
            return total is null ? summary : $"{summary} · {string.Format(UiStrings.Get("UiMediaTotalLength"), total)}";
        }
    }
    /// <summary>Share of completed members (0–1).</summary>
    public double CompletedFraction => Members.Count == 0 ? 0
        : (double)Members.Count(member => member.Progress?.IsCompleted == true) / Members.Count;
    /// <summary>Whether there is more than one season or chapter to switch between.</summary>
    public bool HasSections => Sections.Count > 2;
    /// <summary>Heading for the member list.</summary>
    public string ListTitle => UiStrings.Get(IsSeries ? "UiMediaEpisodeList" : "UiMediaCourseList");
    /// <summary>Label for adding a member.</summary>
    public string AddLabel => UiStrings.Get(IsSeries ? "UiMediaAddEpisode" : "UiMediaAddUnit");
    /// <summary>Options for filtering available seasons or chapters.</summary>
    public IReadOnlyList<NotebookGroupSection> Sections { get; }
    /// <summary>Currently selected season or chapter filter.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(VisibleMembers))]
    public partial NotebookGroupSection? SelectedSection { get; set; }
    /// <summary>Members shown in the selected section.</summary>
    public IReadOnlyList<NotebookGroupMember> VisibleMembers => SelectedSection is { IsAll: false } section
        ? Members.Where(member => member.Entry.MediaDetails?.SectionNumber == section.Number).ToArray() : Members;
    /// <summary>Continues the suggested member.</summary>
    public IAsyncRelayCommand ResumeCommand { get; }
    /// <summary>Opens the new notebook form with this group preselected.</summary>
    public IRelayCommand AddMemberCommand { get; }

    internal static string SectionLabel(MediaKind kind, int? number) => number switch
    {
        null => UiStrings.Get("UiMediaUnnumbered"),
        0 when kind == MediaKind.Series => UiStrings.Get("UiMediaSpecials"),
        _ => string.Format(UiStrings.Get(kind == MediaKind.Series ? "UiMediaSeason" : "UiMediaChapter"), number),
    };

    internal static string PositionLabel(MediaKind kind, NotebookMediaDetails? details)
    {
        var sectionLabel = details?.SectionNumber is { } section ? SectionLabel(kind, section) : null;
        var itemLabel = details?.ItemNumber is { } item
            ? string.Format(UiStrings.Get(kind == MediaKind.Series ? "UiMediaEpisode" : "UiMediaUnit"), item) : null;
        return (sectionLabel, itemLabel) switch
        {
            (not null, not null) => $"{sectionLabel} · {itemLabel}",
            (not null, null) => $"{sectionLabel} · {UiStrings.Get("UiMediaUnnumbered")}",
            _ => itemLabel ?? UiStrings.Get("UiMediaUnnumbered"),
        };
    }
}

/// <summary>A season or chapter filter option.</summary>
public sealed record NotebookGroupSection(int? Number, string Label, bool IsAll = false)
{
    /// <inheritdoc />
    public override string ToString() => Label;
}

/// <summary>A notebook and its location and learning status within the group.</summary>
public sealed class NotebookGroupMember(LibraryEntry entry, string positionLabel, string progressLabel, NotebookStudyProgress? progress)
{
    /// <summary>Indexed member notebook.</summary>
    public LibraryEntry Entry { get; } = entry;
    /// <summary>Season and episode or chapter and lesson.</summary>
    public string PositionLabel { get; } = positionLabel;
    /// <summary>Personal learning status.</summary>
    public string ProgressLabel { get; } = progressLabel;
    internal NotebookStudyProgress? Progress { get; } = progress;
    /// <summary>Progress bar value (0–1): completed, or how far the video was watched.</summary>
    public double Fraction { get; init; }
    /// <summary>Material length, when known.</summary>
    public string? Duration { get; init; }
    /// <summary>Episode or lesson number for the list's number column ("01"), or "–" when unnumbered.</summary>
    public string NumberLabel => Entry.MediaDetails?.ItemNumber is { } number
        ? number.ToString("00", System.Globalization.CultureInfo.InvariantCulture) : "–";
    /// <summary>Status and length under the title: "學習中 · 24 分鐘".</summary>
    public string StatusLine => Duration is null ? ProgressLabel : $"{ProgressLabel} · {Duration}";
}

/// <summary>A shelf category with cards for distinct standalone titles or groups.</summary>
public sealed record ShelfDisplayFolder(string Name, IReadOnlyList<ShelfDisplayCard> Cards, bool ShowHeading = true);

/// <summary>A shelf poster for a single notebook or grouped material.</summary>
public sealed record ShelfDisplayCard(string Title, string? CoverPath, string Subtitle, LibraryEntry? Entry, NotebookGroupViewModel? Group)
{
    /// <summary>Material length shown on the cover, when known.</summary>
    public string? Duration { get; init; }
}
