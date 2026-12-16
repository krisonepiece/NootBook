using System.Globalization;
using Avalonia.Automation;
using Avalonia.Controls;
using NootBook.Desktop.Services;
using NootBook.Desktop.ViewModels;
using NootBook.Domain.Media;
using NootBook.Domain.Notebooks;

namespace NootBook.Desktop.Views;

internal sealed partial class NotebookMediaDetailsFields : UserControl
{
    private readonly Dictionary<MediaKind, Draft> drafts = [];
    private MediaKind kind = MediaKind.Video;
    private IReadOnlyList<NotebookMediaGroupChoice> groups = [];
    private Guid newGroupId;
    private bool updating;

    public NotebookMediaDetailsFields()
    {
        InitializeComponent();
        Group.SelectionChanged += (_, _) =>
        {
            if (updating)
                return;
            GroupNameFields.IsVisible = SelectedGroup?.Id == Guid.Empty;
            ItemError.IsVisible = false;
            Changed(GroupError);
            if (GroupNameFields.IsVisible)
                GroupName.Focus();
        };
        GroupName.TextChanged += (_, _) => Changed(GroupError);
        SectionNumber.TextChanged += (_, _) =>
        {
            ItemError.IsVisible = false;
            Changed(SectionError);
        };
        ItemNumber.TextChanged += (_, _) => Changed(ItemError);
        SectionTitle.TextChanged += (_, _) => Changed(null);
        ReleaseYear.TextChanged += (_, _) => Changed(YearError);
    }

    internal event EventHandler? DetailsChanged;

    private GroupOption? SelectedGroup => Group.SelectedItem as GroupOption;

    internal static string TitleLabel(MediaKind kind) => UiStrings.Get(kind switch
    {
        MediaKind.Series => "UiNotebookEditorEpisodeTitle",
        MediaKind.Course => "UiNotebookEditorLessonTitle",
        _ => "UiTitleRequired",
    });

    /// <summary>Label text without the trailing required mark, for accessible names.</summary>
    internal static string WithoutRequiredMark(string label) => label.TrimEnd().TrimEnd('*').TrimEnd();

    /// <summary>Shows a required field label as design §6 asks: the text followed by a red <c>*</c>.</summary>
    internal static void SetRequiredLabel(TextBlock label, string text)
    {
        var mark = new Avalonia.Controls.Documents.Run("*");
        mark.Bind(Avalonia.Controls.Documents.TextElement.ForegroundProperty, label.GetResourceObservable("DangerBrush"));
        label.Inlines = new Avalonia.Controls.Documents.InlineCollection { new Avalonia.Controls.Documents.Run(WithoutRequiredMark(text) + " "), mark };
    }

    internal void Initialize(MediaKind value, NotebookMediaDetails? details, IReadOnlyList<NotebookMediaGroupChoice> choices)
    {
        drafts.Clear();
        kind = value;
        groups = choices;
        WriteDraft(new(details?.GroupId, details?.GroupName, Guid.NewGuid(), null,
            Format(details?.SectionNumber), Format(details?.ItemNumber), details?.SectionTitle, Format(details?.ReleaseYear)));
    }

    internal void SetKind(MediaKind value, IReadOnlyList<NotebookMediaGroupChoice> choices)
    {
        drafts[kind] = ReadDraft();
        kind = value;
        groups = choices;
        WriteDraft(drafts.TryGetValue(kind, out var draft) ? draft : new(null, null, Guid.NewGuid()));
    }

    internal void AcceptDetails(NotebookMediaDetails? details, IReadOnlyList<NotebookMediaGroupChoice> choices)
    {
        groups = choices;
        WriteDraft(ReadDraft() with { GroupId = details?.GroupId, GroupName = details?.GroupName,
            NewGroupId = Guid.NewGuid(), NewGroupName = null });
    }

    private Draft ReadDraft() => new(SelectedGroup?.Id, SelectedGroup?.Name, newGroupId, GroupName.Text,
        SectionNumber.Text, ItemNumber.Text, SectionTitle.Text, ReleaseYear.Text);

    private void WriteDraft(Draft draft)
    {
        updating = true;
        try
        {
            var isSeries = kind == MediaKind.Series;
            var isCourse = kind == MediaKind.Course;
            var isMovie = kind == MediaKind.Movie;
            IsVisible = isSeries || isCourse || isMovie;
            GroupFields.IsVisible = isSeries || isCourse;
            YearFields.IsVisible = isMovie;
            SectionTitleFields.IsVisible = isCourse;
            SectionHeading.Text = UiStrings.Get(kind switch
            {
                MediaKind.Series => "UiNotebookEditorSeriesDetails",
                MediaKind.Course => "UiNotebookEditorCourseDetails",
                _ => "UiNotebookEditorMovieDetails",
            });
            SetLabel(GroupLabel, Group, isSeries ? "UiNotebookEditorSeriesGroup" : "UiNotebookEditorCourseGroup");
            SetLabel(GroupNameLabel, GroupName, isSeries ? "UiNotebookEditorSeriesName" : "UiNotebookEditorCourseName");
            SetLabel(SectionLabel, SectionNumber, isSeries ? "UiNotebookEditorSeason" : "UiNotebookEditorChapter");
            SetLabel(ItemLabel, ItemNumber, isSeries ? "UiNotebookEditorEpisode" : "UiNotebookEditorLesson");
            newGroupId = draft.NewGroupId;
            if (isSeries || isCourse)
                BuildGroupChoices(draft);
            GroupNameFields.IsVisible = SelectedGroup?.Id == Guid.Empty;
            GroupName.Text = draft.NewGroupName;
            SectionNumber.Text = draft.Section;
            ItemNumber.Text = draft.Item;
            SectionTitle.Text = draft.SectionTitle;
            ReleaseYear.Text = draft.Year;
            GroupError.IsVisible = SectionError.IsVisible = ItemError.IsVisible = YearError.IsVisible = false;
        }
        finally
        {
            updating = false;
        }
    }

    private void BuildGroupChoices(Draft draft)
    {
        var options = new List<GroupOption> { new(null, null, UiStrings.Get("UiNotebookEditorUngrouped")) };
        var relevantGroups = groups.Where(group => group.Kind == kind).ToLookup(group => (group.GroupName, group.Caption));
        foreach (var matchingGroups in relevantGroups)
        {
            foreach (var group in matchingGroups)
            {
                var label = string.IsNullOrWhiteSpace(group.Caption) ? group.GroupName : $"{group.GroupName} · {group.Caption}";
                if (matchingGroups.Skip(1).Any())
                    label += $" · {group.GroupId.ToString()[..8]}";
                options.Add(new(group.GroupId, group.GroupName, label));
            }
        }
        if (draft.GroupId is { } id && id != Guid.Empty && options.All(option => option.Id != id) && draft.GroupName is { } name)
            options.Add(new(id, name, name));
        options.Add(new(Guid.Empty, null, UiStrings.Get(kind == MediaKind.Series
            ? "UiNotebookEditorNewSeries" : "UiNotebookEditorNewCourse")));
        Group.ItemsSource = options;
        Group.SelectedItem = options.FirstOrDefault(option => option.Id == draft.GroupId) ?? options[0];
    }

    private void Changed(TextBlock? error)
    {
        if (updating)
            return;
        if (error is not null)
            error.IsVisible = false;
        DetailsChanged?.Invoke(this, EventArgs.Empty);
    }

    internal bool TryGetDetails(out NotebookMediaDetails? details, bool showErrors = true)
    {
        details = null;
        if (kind == MediaKind.Movie)
        {
            if (!TryNumber(ReleaseYear, YearError, "UiNotebookEditorYearError", 1, 9999, showErrors, out var year))
                return false;
            details = year is null ? null : new(ReleaseYear: year);
            return true;
        }
        if (kind is not (MediaKind.Series or MediaKind.Course))
            return true;

        var selection = SelectedGroup;
        var createsGroup = selection?.Id == Guid.Empty;
        var groupId = createsGroup ? newGroupId : selection?.Id;
        var groupName = createsGroup ? GroupName.Text?.Trim() : selection?.Name;
        if (createsGroup && string.IsNullOrWhiteSpace(groupName))
            return Invalid(GroupName, GroupError, kind == MediaKind.Series
                ? "UiNotebookEditorSeriesNameError" : "UiNotebookEditorCourseNameError", showErrors);

        var isSeries = kind == MediaKind.Series;
        if (!TryNumber(SectionNumber, SectionError, isSeries ? "UiNotebookEditorSeasonError" : "UiNotebookEditorChapterError",
                isSeries ? 0 : 1, int.MaxValue, showErrors, out var section) ||
            !TryNumber(ItemNumber, ItemError, isSeries ? "UiNotebookEditorEpisodeError" : "UiNotebookEditorLessonError",
                1, int.MaxValue, showErrors, out var item))
            return false;

        details = NotebookMediaDetails.Normalize(kind, new(groupId, groupName, section, item,
            isSeries ? null : SectionTitle.Text));
        return true;
    }

    internal void ShowDuplicatePosition(string message)
    {
        ItemError.Text = message;
        ItemError.IsVisible = true;
        ItemNumber.Focus();
    }

    private static bool TryNumber(TextBox field, TextBlock error, string key, int minimum, int maximum, bool showErrors, out int? value)
    {
        value = null;
        if (string.IsNullOrWhiteSpace(field.Text))
            return true;
        if (!int.TryParse(field.Text, NumberStyles.Integer, CultureInfo.CurrentCulture, out var number) || number < minimum || number > maximum)
            return Invalid(field, error, key, showErrors);
        value = number;
        return true;
    }

    private static bool Invalid(TextBox field, TextBlock error, string key, bool show)
    {
        if (show)
        {
            error.Text = UiStrings.Get(key);
            error.IsVisible = true;
            field.Focus();
        }
        return false;
    }

    private static void SetLabel(TextBlock label, Control field, string key)
    {
        var text = UiStrings.Get(key);
        label.Text = text;
        AutomationProperties.SetName(field, text);
    }

    private static string? Format(int? value) => value?.ToString(CultureInfo.CurrentCulture);

    private sealed record GroupOption(Guid? Id, string? Name, string Label)
    {
        public override string ToString() => Label;
    }

    private sealed record Draft(Guid? GroupId, string? GroupName, Guid NewGroupId, string? NewGroupName = null,
        string? Section = null, string? Item = null, string? SectionTitle = null, string? Year = null);
}
