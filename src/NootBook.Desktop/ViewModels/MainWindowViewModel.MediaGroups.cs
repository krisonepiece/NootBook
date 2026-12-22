using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using NootBook.Application.Library;
using NootBook.Desktop.Services;
using NootBook.Domain.Media;
using NootBook.Domain.Notebooks;
using NootBook.Package.Sqlite;

namespace NootBook.Desktop.ViewModels;

public partial class MainWindowViewModel
{
    private NotebookGroupViewModel? groupReturn;
    private IReadOnlyDictionary<Guid, NotebookStudyProgress> shelfProgress = new Dictionary<Guid, NotebookStudyProgress>();
    private IReadOnlyDictionary<Guid, string> groupCovers = new Dictionary<Guid, string>();

    internal Func<NotebookViewModel, Guid, Task>? ResumeGroupVideo { get; set; }

    /// <summary>Visible cover cards, grouped within the existing book categories.</summary>
    public ObservableCollection<ShelfDisplayFolder> ShelfDisplays { get; } = [];

    /// <summary>Selected material type. Zero displays all types.</summary>
    [ObservableProperty]
    public partial int SelectedShelfKindIndex { get; set; }

    /// <summary>Material type and position of the recent notebook.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(RecentDetail))]
    public partial string? RecentMaterialLabel { get; private set; }

    /// <summary>Study progress of the recent notebook (0–1); see <see cref="HasRecentProgress"/>.</summary>
    [ObservableProperty]
    public partial double RecentProgress { get; private set; }

    /// <summary>Whether the recent notebook has a known progress to draw.</summary>
    [ObservableProperty]
    public partial bool HasRecentProgress { get; private set; }

    /// <summary>The 繼續學習 row is shown only on the unfiltered shelf.</summary>
    [ObservableProperty]
    public partial bool ShowRecent { get; private set; }

    /// <summary>Label of the selected material type, shown as a clearable chip.</summary>
    [ObservableProperty]
    public partial string? ShelfKindLabel { get; private set; }

    /// <summary>Number of covers on the filtered shelf.</summary>
    [ObservableProperty]
    public partial int ShelfCardCount { get; private set; }

    /// <summary>Cover of the recent notebook: its own, or its series or course cover.</summary>
    [ObservableProperty]
    public partial string? RecentCoverPath { get; private set; }

    /// <summary>Length of the recent notebook, shown on its cover.</summary>
    [ObservableProperty]
    public partial string? RecentDurationLabel { get; private set; }

    partial void OnSelectedShelfKindIndexChanged(int value) => RefreshShelf();



    /// <summary>Shows the notice about damaged learning data until it can be read again.</summary>
    [ObservableProperty]
    public partial bool LearningDataDamaged { get; private set; }

    /// <summary>Loads learning progress for the shelf. Damaged learning data is reported, but never hides the notebooks.</summary>
    private async Task RefreshShelfProgressAsync()
    {
        try
        {
            shelfProgress = await services.Learning.LoadNotebookProgressAsync();
            LearningDataDamaged = false;
        }
        catch (Exception exception) when (SqliteLearningStore.IsCorruption(exception))
        {
            DesktopDiagnostics.Failure("The private learning data is damaged.", exception);
            shelfProgress = new Dictionary<Guid, NotebookStudyProgress>();
            LearningDataDamaged = true;
        }
    }

    private async Task RefreshGroupCoversAsync() => groupCovers = await services.Library.ListGroupCoversAsync();

    /// <summary>A series or course cover, or else the first episode in order that has its own.</summary>
    private string? GroupCover(Guid groupId, IEnumerable<LibraryEntry> members) =>
        groupCovers.GetValueOrDefault(groupId) ?? SortMembers(members).FirstOrDefault(entry => entry.CoverPath is not null)?.CoverPath;

    internal bool IsGroupMember(LibraryEntry entry) => GroupKey(entry) is not null;

    internal bool HasGroupCover(NotebookGroupViewModel group) => groupCovers.ContainsKey(group.Id);

    private string? EffectiveCover(LibraryEntry entry) =>
        entry.CoverPath ?? (GroupKey(entry) is { } key ? GroupCover(key.Id, Notebooks.Where(other => GroupKey(other) == key)) : null);

    /// <summary>Imports or removes the cover of a series or course.</summary>
    public Task SetGroupCoverAsync(NotebookGroupViewModel group, string? sourcePath) =>
        RunSafeAsync(() => SaveGroupCoverAsync(group.Id, () => sourcePath is null ? null : NotebookCoverStorage.Import(sourcePath)));

    /// <summary>Saves a previewed clipboard image as a series or course cover.</summary>
    internal Task SetGroupCoverImageAsync(NotebookGroupViewModel group, byte[] image) =>
        RunSafeAsync(() => SaveGroupCoverAsync(group.Id, () =>
        {
            using var stream = new MemoryStream(image, writable: false);
            return NotebookCoverStorage.Import(stream);
        }));

    private async Task SaveGroupCoverAsync(Guid groupId, Func<string?> import)
    {
        var previous = groupCovers.GetValueOrDefault(groupId);
        var cover = await Task.Run(import);
        try
        {
            await services.Library.UpdateGroupCoverAsync(groupId, cover);
        }
        catch
        {
            NotebookCoverStorage.Remove(cover);
            throw;
        }
        await RefreshGroupCoversAsync();
        RemoveUnusedCover(previous);
        RefreshShelf();
        RefreshOrCloseOpenGroup();
        StatusMessage = UiStrings.Get(cover is null ? "UiCoverRemoved" : "UiCoverUpdated");
    }

    private void RemoveUnusedCover(string? path)
    {
        if (path is not null && !Notebooks.Any(entry => entry.CoverPath == path) && !groupCovers.Values.Contains(path))
            NotebookCoverStorage.Remove(path);
    }

    // A version kept after an update stands on its own, so its series does not count the same episode twice.
    private static (MediaKind Kind, Guid Id)? GroupKey(LibraryEntry entry) =>
        entry.SupersededAt is null && entry.Kind is MediaKind.Series or MediaKind.Course && entry.MediaDetails?.GroupId is { } id ? (entry.Kind.Value, id) : null;

    private static string MaterialLabel(LibraryEntry entry)
    {
        var kind = entry.Kind ?? MediaKind.Video;
        var label = NotebookKindLabel.For(kind);
        label = kind switch
        {
            MediaKind.Movie when entry.MediaDetails?.ReleaseYear is { } year => $"{label} · {year}",
            MediaKind.Series or MediaKind.Course when entry.MediaDetails is { } details =>
                $"{label} · {NotebookGroupViewModel.PositionLabel(kind, details)}",
            _ => label,
        };
        return entry.SupersededAt is { } replaced
            ? $"{string.Format(UiStrings.Get("UiPreviousVersionDate"), replaced.LocalDateTime.ToString("d", System.Globalization.CultureInfo.CurrentCulture))} · {label}"
            : label;
    }

    internal static string ShelfTitle(LibraryEntry entry) => entry.SupersededAt is null ? entry.Title : PreviousVersionTitle(entry.Title);

    private static string PreviousVersionTitle(string title) => string.Format(UiStrings.Get("UiPreviousVersionTitle"), title);

    private static string WithDuration(string label, LibraryEntry entry) =>
        DurationLabel.For(entry.DurationMs) is { } duration ? $"{label} · {duration}" : label;

    private string ProgressLabel(LibraryEntry entry)
    {
        var progress = shelfProgress.GetValueOrDefault(entry.NotebookId);
        return UiStrings.Get(progress?.IsCompleted == true ? "UiMediaCompleted"
            : progress?.HasActivity == true ? "UiMediaInProgress" : "UiMediaNotStarted");
    }

    /// <summary>Completed = 1; otherwise the furthest video position over the length, when both are known.</summary>
    private double? ProgressFraction(LibraryEntry entry) => shelfProgress.GetValueOrDefault(entry.NotebookId) switch
    {
        { IsCompleted: true } => 1,
        { VideoPositionMs: > 0 and var position } when entry.DurationMs is > 0 and var length =>
            Math.Clamp((double)position / length, 0, 1),
        _ => null,
    };

    /// <summary>m:ss (h:mm:ss past an hour), per design §3.</summary>
    internal static string ClockLabel(long milliseconds)
    {
        var time = TimeSpan.FromMilliseconds(Math.Max(0, milliseconds));
        return time.TotalHours >= 1
            ? time.ToString(@"h\:mm\:ss", System.Globalization.CultureInfo.InvariantCulture)
            : time.ToString(@"mm\:ss", System.Globalization.CultureInfo.InvariantCulture);
    }

    private void RefreshShelfDisplays()
    {
        RecentMaterialLabel = RecentNotebook is { } recent ? $"{MaterialLabel(recent)} · {ProgressLabel(recent)}" : null;
        var recentProgress = RecentNotebook is { } current ? ProgressFraction(current) : null;
        RecentProgress = recentProgress ?? 0;
        HasRecentProgress = recentProgress is not null;
        ShelfKindLabel = SelectedShelfKindIndex is >= 1 and <= 5 ? NotebookKindLabel.For((MediaKind)(SelectedShelfKindIndex - 1)) : null;
        ShowRecent = RecentNotebook is not null && ShelfQuery.Trim().Length == 0 && ShelfCategory is null && ShelfKindLabel is null;
        RecentDurationLabel = DurationLabel.For(RecentNotebook?.DurationMs);
        RecentCoverPath = RecentNotebook is { } latest ? EffectiveCover(latest) : null;
        ShelfDisplays.Clear();
        var visibleGroups = new HashSet<(MediaKind Kind, Guid Id)>();
        var showHeadings = ShelfGroups.Any(folder => folder.Category is not null);
        foreach (var folder in ShelfGroups)
        {
            var cards = new List<ShelfDisplayCard>();
            foreach (var entry in folder.Notebooks)
            {
                if (GroupKey(entry) is { } key)
                {
                    if (visibleGroups.Add(key) && CreateGroup(key) is { } group)
                        cards.Add(new(group.Title, group.CoverPath, $"{NotebookKindLabel.For(key.Kind)} · {group.ProgressLabel}", null, group));
                    continue;
                }
                cards.Add(new(ShelfTitle(entry), entry.CoverPath, $"{MaterialLabel(entry)} · {ProgressLabel(entry)}", entry, null)
                    { Duration = DurationLabel.For(entry.DurationMs) });
            }
            if (cards.Count > 0)
                ShelfDisplays.Add(new(folder.Name, cards, showHeadings));
        }
        ShelfCardCount = ShelfDisplays.Sum(folder => folder.Cards.Count);
    }

    private static IOrderedEnumerable<LibraryEntry> SortMembers(IEnumerable<LibraryEntry> entries) => entries
        .OrderBy(entry => entry.MediaDetails?.SectionNumber is null || entry.MediaDetails?.ItemNumber is null)
        .ThenBy(entry => entry.MediaDetails?.SectionNumber)
        .ThenBy(entry => entry.MediaDetails?.ItemNumber)
        .ThenBy(entry => entry.Title, StringComparer.CurrentCultureIgnoreCase);

    private NotebookGroupViewModel? CreateGroup((MediaKind Kind, Guid Id) key, NotebookGroupSection? section = null)
    {
        var entries = Notebooks.Where(entry => GroupKey(entry) == key).ToArray();
        var recent = entries.MaxBy(entry => entry.LastOpenedAt);
        if (recent?.MediaDetails?.GroupName is not { } title)
            return null;

        var members = SortMembers(entries).Select(entry => new NotebookGroupMember(entry,
            WithDuration(NotebookGroupViewModel.PositionLabel(key.Kind, entry.MediaDetails), entry), ProgressLabel(entry),
            shelfProgress.GetValueOrDefault(entry.NotebookId))
            {
                Fraction = ProgressFraction(entry) ?? 0,
                Duration = DurationLabel.For(entry.DurationMs),
            }).ToArray();
        var cover = GroupCover(key.Id, entries);
        NotebookGroupViewModel group = null!;
        group = new NotebookGroupViewModel(key.Id, key.Kind, title, cover, members,
            entry => OpenGroupMemberAsync(entry, resume: true), () => StartGroupMember(group));
        if (section is not null)
            group.SelectedSection = group.Sections.FirstOrDefault(option => option.Number == section.Number && option.IsAll == section.IsAll)
                ?? group.Sections[0];
        return group;
    }

    /// <summary>Refreshes the open series/course page after a member left it; closes it when no member remains.</summary>
    private void RefreshOrCloseOpenGroup()
    {
        if (CurrentPage is NotebookGroupViewModel group && CreateGroup((group.Kind, group.Id), group.SelectedSection) is null)
            CurrentPage = null;
        else
            RefreshOpenGroup();
    }

    private void RefreshOpenGroup()
    {
        if (CurrentPage is NotebookGroupViewModel group && CreateGroup((group.Kind, group.Id), group.SelectedSection) is { } updated)
            CurrentPage = updated;
        if (CurrentPage is NotebookViewModel editor)
            UpdateNotebookNavigation(editor);
    }

    /// <summary>Opens the current group members from a bookshelf card.</summary>
    public void OpenShelfGroup(NotebookGroupViewModel group)
    {
        ++navigationVersion;
        groupReturn = null;
        LibrarySelection = null;
        CurrentPage = CreateGroup((group.Kind, group.Id), group.SelectedSection) ?? group;
        _ = RunSafeAsync(async () =>
        {
            await RefreshShelfProgressAsync();
            RefreshShelf();
            if (CurrentPage is NotebookGroupViewModel shown && shown.Id == group.Id)
                RefreshOpenGroup();
        });
    }

    internal IReadOnlyList<NotebookMediaGroupChoice> GetMediaGroups(MediaKind kind) =>
        GetAllMediaGroups().Where(choice => choice.Kind == kind).ToArray();

    private NotebookMediaDetails? UseRegisteredGroupName(MediaKind kind, NotebookMediaDetails? details)
    {
        if (details?.GroupId is not { } id)
            return details;
        var name = Notebooks.Where(entry => GroupKey(entry) == (kind, id)).MaxBy(entry => entry.LastOpenedAt)?.MediaDetails?.GroupName;
        return name is null ? details : details with { GroupName = name };
    }

    private IReadOnlyList<NotebookMediaGroupChoice> GetAllMediaGroups() => Notebooks
        .Where(entry => GroupKey(entry).HasValue).GroupBy(entry => GroupKey(entry)!.Value)
        .Select(group =>
        {
            var sample = group.MaxBy(entry => entry.LastOpenedAt)!;
            var label = string.Format(UiStrings.Get(group.Key.Kind == MediaKind.Series ? "UiMediaSeriesProgress" : "UiMediaCourseProgress"),
                group.Count(entry => shelfProgress.GetValueOrDefault(entry.NotebookId)?.IsCompleted == true), group.Count());
            return new NotebookMediaGroupChoice(group.Key.Id, sample.MediaDetails!.GroupName!, group.Key.Kind, $"{label} · {sample.Title}");
        }).OrderBy(choice => choice.GroupName, StringComparer.CurrentCultureIgnoreCase).ToArray();

    private void CheckGroupPosition(MediaKind kind, NotebookMediaDetails? details, Guid? editingId = null)
    {
        if (details is not { GroupId: { } groupId, ItemNumber: { } item })
            return;
        var duplicate = Notebooks.FirstOrDefault(entry => entry.NotebookId != editingId && GroupKey(entry) == (kind, groupId) &&
            entry.MediaDetails is { } position && position.SectionNumber == details.SectionNumber && position.ItemNumber == item);
        if (duplicate is not null)
            throw new UiException("UiMediaDuplicatePosition", value: duplicate.Title);
    }

    private void StartGroupMember(NotebookGroupViewModel group, int? preferredSection = null)
    {
        groupReturn = group;
        var section = preferredSection ?? (group.SelectedSection is { IsAll: false } selected ? selected.Number
            : group.Members.Select(member => member.Entry.MediaDetails?.SectionNumber).Max()) ?? 1;
        var sameSection = group.Members.Where(member => member.Entry.MediaDetails?.SectionNumber == section).ToArray();
        var greatestNumber = sameSection.Select(member => member.Entry.MediaDetails?.ItemNumber).Max() ?? 0;
        var chapter = sameSection.Select(member => member.Entry.MediaDetails?.SectionTitle).FirstOrDefault(name => name is not null);
        CurrentPage = new NewNotebookViewModel(services.CreateBuildHandler, async directory => await OpenAsync(directory))
        {
            Kind = group.Kind,
            MediaGroups = GetAllMediaGroups(),
            MediaDetails = new(group.Id, group.Title, section, greatestNumber == int.MaxValue ? null : greatestNumber + 1, chapter),
            CheckMediaPosition = (kind, details) => CheckGroupPosition(kind, details),
            ImportSubtitles = false,
        };
    }

    /// <summary>Opens an episode's notebook page without starting playback.</summary>
    internal Task OpenGroupMemberAsync(LibraryEntry entry) => OpenGroupMemberAsync(entry, resume: false);

    /// <summary>Opens an episode and resumes its video (or subtitle position when no video is linked).</summary>
    internal Task ResumeGroupMemberAsync(LibraryEntry entry) => OpenGroupMemberAsync(entry, resume: true);

    private Task OpenGroupMemberAsync(LibraryEntry entry, bool resume) => RunSafeAsync(async () =>
    {
        if (CurrentPage is NotebookGroupViewModel group)
            groupReturn = group;
        var editor = await OpenShelfEntryAsync(entry);
        if (editor is not null && resume)
            await ResumeNotebookStudyAsync(editor);
    });

    private async Task<NotebookViewModel?> OpenShelfEntryAsync(LibraryEntry entry)
    {
        await services.Library.MarkOpenedAsync(entry, DateTimeOffset.UtcNow);
        var editor = await OpenAsync(entry.Directory, register: false);
        return ReferenceEquals(CurrentPage, editor) && editor.Snapshot.NotebookId == entry.NotebookId ? editor : null;
    }

    internal Task ResumeNotebookStudyAsync(NotebookViewModel book) => RunSafeAsync(async () =>
    {
        if (OperatingSystem.IsWindows() && ResumeGroupVideo is { } play &&
            LocalVideoLinks.Find(book.Snapshot.NotebookId) is { } link && File.Exists(link.Path))
        {
            await play(book, link.SourceId);
            await RefreshShelfProgressAsync();
            book.ApplyStudyProgress(shelfProgress.GetValueOrDefault(book.Snapshot.NotebookId));
        }
        else
        {
            book.ResumeSubtitleStudy();
        }
    });

    internal void OpenNotebookGroup(NotebookViewModel book)
    {
        if (book.Snapshot.MediaDetails?.GroupId is { } id && CreateGroup((book.Snapshot.Kind, id)) is { } group)
            OpenShelfGroup(group);
    }

    internal Task ToggleNotebookCompletedAsync(NotebookViewModel book) => RunSafeAsync(async () =>
    {
        await services.Learning.SetNotebookCompletedAsync(book.Snapshot.NotebookId, !book.IsStudyCompleted);
        await RefreshShelfProgressAsync();
        book.ApplyStudyProgress(shelfProgress.GetValueOrDefault(book.Snapshot.NotebookId));
        UpdateNotebookNavigation(book);
        RefreshShelf();
    });

    private NotebookGroupMember? NextGroupMember(NotebookViewModel book)
    {
        if (book.Snapshot.MediaDetails is not { GroupId: { } id, ItemNumber: { } number } current ||
            CreateGroup((book.Snapshot.Kind, id)) is not { } group)
            return null;
        return group.Members.SkipWhile(member => member.Entry.NotebookId != book.Snapshot.NotebookId).Skip(1)
            .FirstOrDefault(member => member.Entry.MediaDetails is { SectionNumber: not null, ItemNumber: { } next } details &&
                (details.SectionNumber != current.SectionNumber || next != number));
    }

    private void UpdateNotebookNavigation(NotebookViewModel book)
    {
        var grouped = book.Snapshot.MediaDetails?.GroupId is { } id && CreateGroup((book.Snapshot.Kind, id)) is not null;
        var series = book.Snapshot.Kind == MediaKind.Series;
        var next = grouped && book.IsStudyCompleted ? NextGroupMember(book) : null;
        book.NextMemberLabel = !grouped || !book.IsStudyCompleted ? null : next is { } member
            ? string.Format(UiStrings.Get(series ? "UiMediaNextEpisode" : "UiMediaNextUnit"), $"{member.PositionLabel} · {member.Entry.Title}")
            : UiStrings.Get(series ? "UiMediaAddEpisode" : "UiMediaAddUnit");
    }

    internal async Task OpenNextGroupMemberAsync(NotebookViewModel book)
    {
        if (book.Snapshot.MediaDetails?.GroupId is not { } id || !book.IsStudyCompleted ||
            CreateGroup((book.Snapshot.Kind, id)) is not { } group)
            return;
        groupReturn = group;
        if (NextGroupMember(book) is { } next)
            await OpenGroupMemberAsync(next.Entry, resume: false);
        else
            StartGroupMember(group, book.Snapshot.MediaDetails.SectionNumber);
    }

    [RelayCommand]
    private void BackFromNotebook()
    {
        if (groupReturn is { } group)
            OpenShelfGroup(group);
        else
            ShowLibrary();
    }

    internal Task RenameNotebookGroupAsync(NotebookGroupViewModel group, string name) => RunSafeAsync(async () =>
    {
        name = name.Trim();
        if (name.Length == 0)
            throw new UiException("UiNotebookNameRequired");
        var entries = Notebooks.Where(entry => GroupKey(entry) == (group.Kind, group.Id)).ToArray();
        var edits = new List<(LibraryEntry Entry, Notebook Snapshot)>();
        foreach (var entry in entries)
        {
            if (busyNotebooks.ContainsKey(entry.Directory))
                throw new UiException("UiNotebookBusy");
            var snapshot = await services.Notebooks.LoadAsync(entry.Directory);
            if (snapshot?.NotebookId != entry.NotebookId || snapshot.Kind != group.Kind || snapshot.MediaDetails?.GroupId != group.Id)
                throw new UiException("UiNotebookChanged");
            edits.Add((entry, snapshot));
        }
        try
        {
            foreach (var (entry, snapshot) in edits)
            {
                var details = snapshot.MediaDetails! with { GroupName = name };
                var updated = await services.Notebooks.EditAsync(entry.Directory, snapshot.Revision, current =>
                    current.NotebookId == snapshot.NotebookId ? current.WithMediaDetails(details) : throw new UiException("UiNotebookChanged"));
                await services.Library.UpdateOrganizationAsync(entry with { MediaDetails = updated.MediaDetails });
            }
        }
        finally
        {
            UpdateLibrary(await ListLibraryAsync(), null);
            RefreshOpenGroup();
        }
    });
}
