using NootBook.Application.Library;
using NootBook.Desktop.Services;
using NootBook.Desktop.ViewModels;
using NootBook.Domain.Dialogues;
using NootBook.Domain.Media;
using NootBook.Domain.Notebooks;
using NootBook.Infrastructure.Persistence;
using NootBook.Package.Sqlite;
using NootBook.Tests.Fakes;

namespace NootBook.Tests.Desktop;

public sealed class MediaGroupTests : IDisposable
{
    private readonly DirectoryInfo root = Directory.CreateTempSubdirectory("nootbook-groups-test-");

    [Theory]
    [InlineData(0, "00:00")]
    [InlineData(192_000, "03:12")]
    [InlineData(3_723_000, "1:02:03")]
    public void ShelfClockLabelsUseMinutesAndSeconds(long milliseconds, string expected) =>
        Assert.Equal(expected, MainWindowViewModel.ClockLabel(milliseconds));

    [Fact]
    public async Task ShelfGroupsOrderedEpisodesByIdentity()
    {
        using var services = CreateServices();
        var groupId = Guid.NewGuid();
        var early = await AddNotebookAsync(services, "Episode two", MediaKind.Series, new(groupId, "Harbor", 1, 2));
        var later = await AddNotebookAsync(services, "Episode ten", MediaKind.Series, new(groupId, "Harbor", 1, 10));
        var after = await AddNotebookAsync(services, "Return", MediaKind.Series, new(groupId, "Harbor", 2, 1));
        var unnumbered = await AddNotebookAsync(services, "Trailer", MediaKind.Series, new(groupId, "Harbor"));
        await AddNotebookAsync(services, "Special", MediaKind.Series, new(Guid.NewGuid(), "Harbor", 0, 1));
        await AddNotebookAsync(services, "Unit one", MediaKind.Course, new(Guid.NewGuid(), "Course", 1, 1, "Greetings"));
        var shell = new MainWindowViewModel(services);
        await shell.LoadAsync();

        shell.SelectedShelfKindIndex = (int)MediaKind.Series + 1;
        shell.ShelfQuery = "Harbor";
        var groups = Assert.Single(shell.ShelfDisplays).Cards.Select(card => Assert.IsType<NotebookGroupViewModel>(card.Group));
        Assert.Equal(2, groups.Count());
        var group = Assert.Single(groups, item => item.Id == groupId);
        Assert.Equal([early.NotebookId, later.NotebookId, after.NotebookId, unnumbered.NotebookId],
            group.VisibleMembers.Select(row => row.Entry.NotebookId));
        group.SelectedSection = Assert.Single(group.Sections, section => section.Number == 1);
        Assert.Equal([early.NotebookId, later.NotebookId], group.VisibleMembers.Select(row => row.Entry.NotebookId));
        Assert.All(await services.Library.ListAsync(), entry => Assert.NotNull(entry.Kind));

        await shell.OpenGroupMemberAsync(early);
        var editor = Assert.IsType<NotebookViewModel>(shell.CurrentPage);
        await shell.ToggleNotebookCompletedAsync(editor);
        Assert.True(editor.IsStudyCompleted);
        Assert.NotNull(editor.NextMemberLabel);
        await shell.OpenNextGroupMemberAsync(editor);
        Assert.Equal(later.NotebookId, Assert.IsType<NotebookViewModel>(shell.CurrentPage).Snapshot.NotebookId);
        shell.BackFromNotebookCommand.Execute(null);
        Assert.Equal(groupId, Assert.IsType<NotebookGroupViewModel>(shell.CurrentPage).Id);
    }

    [Fact]
    public async Task EditingRejectsDuplicatePositionsAndGroupRenameKeepsIdentity()
    {
        using var services = CreateServices();
        var id = Guid.NewGuid();
        await AddNotebookAsync(services, "First", MediaKind.Course, new(id, "Japanese", 1, 1));
        var second = await AddNotebookAsync(services, "Second", MediaKind.Course, new(id, "Japanese", 1, 2));
        var shell = new MainWindowViewModel(services);
        await shell.LoadAsync();
        var editor = await shell.LoadNotebookEditorAsync(second);

        await Assert.ThrowsAsync<UiException>(() => shell.SaveNotebookMetadataAsync(editor, editor.Snapshot.Revision,
            editor.Title, "en", "zh-Hant", MediaKind.Course, null, new(id, "Japanese", 1, 1)));
        var group = Assert.IsType<NotebookGroupViewModel>(Assert.Single(Assert.Single(shell.ShelfDisplays).Cards).Group);
        await shell.RenameNotebookGroupAsync(group, "Japanese conversation");
        foreach (var entry in await services.Library.ListAsync())
        {
            Assert.Equal(id, entry.MediaDetails?.GroupId);
            Assert.Equal("Japanese conversation", entry.MediaDetails?.GroupName);
            Assert.Equal(entry.MediaDetails, (await services.Notebooks.LoadAsync(entry.Directory))!.MediaDetails);
        }
    }

    [Fact]
    public async Task CompletionAndSubtitlePositionSurviveBackupAndReopening()
    {
        using var services = CreateServices();
        var first = new Dialogue(Guid.NewGuid(), TimeSpan.Zero, TimeSpan.FromSeconds(1), "First", null);
        var second = new Dialogue(Guid.NewGuid(), TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(3), "Second", null);
        var entry = await AddNotebookAsync(services, "Subtitles", MediaKind.Video, null, [first, second]);
        var studied = DateTimeOffset.UtcNow;
        await services.Learning.SaveSubtitlePositionAsync(entry.NotebookId, second.Id, studied);
        await services.Learning.SaveSubtitlePositionAsync(entry.NotebookId, first.Id, studied.AddSeconds(-1));
        await services.Learning.SetNotebookCompletedAsync(entry.NotebookId, true);
        var file = Path.Combine(root.FullName, "learning.nootbackup");
        await services.Learning.BackupAsync(file);
        await services.Learning.SetNotebookCompletedAsync(entry.NotebookId, false);
        await services.Learning.RestoreAsync(file);

        var shell = new MainWindowViewModel(services);
        await shell.LoadAsync();
        await shell.ContinueNotebookAsync((_, _) => Task.CompletedTask);
        var editor = Assert.IsType<NotebookViewModel>(shell.CurrentPage);
        Assert.True(editor.IsStudyCompleted);
        Assert.Equal(NotebookViewModel.SubtitlesTabIndex, editor.SelectedTab);
        Assert.Equal(second.Id, editor.Selected?.Dialogue.Id);
    }

    private AppServices CreateServices() => new(new MemoryAiConfigurationStore(),
        new JsonLibraryStore(Path.Combine(root.FullName, "library.json")),
        new SqliteLearningStore(Path.Combine(root.FullName, "learning.db")));

    [Fact]
    public async Task SeriesEpisodesShareOneShelfCategory()
    {
        using var services = CreateServices();
        var groupId = Guid.NewGuid();
        var first = await AddNotebookAsync(services, "Pilot", MediaKind.Series, new(groupId, "Harbor", 1, 1));
        await AddNotebookAsync(services, "Second", MediaKind.Series, new(groupId, "Harbor", 1, 2));
        var shell = new MainWindowViewModel(services);
        await shell.LoadAsync();
        var indexed = Assert.Single(shell.Notebooks, entry => entry.NotebookId == first.NotebookId);
        await services.Library.UpdateOrganizationAsync(indexed with { Category = "Sitcoms" });

        // A newer episode without a category joins its series' category when the shelf loads.
        await shell.LoadAsync();
        Assert.All(shell.Notebooks, entry => Assert.Equal("Sitcoms", entry.Category));
        var section = Assert.Single(shell.ShelfDisplays);
        Assert.Equal("Sitcoms", section.Name);
        Assert.True(section.ShowHeading);

        // Renaming the category on one episode moves the whole series.
        await shell.OrganizeNotebookAsync(shell.Notebooks.First(), shell.Notebooks.First().Title, "Comedy");
        Assert.All(await services.Library.ListAsync(), entry => Assert.Equal("Comedy", entry.Category));
    }

    private async Task<LibraryEntry> AddNotebookAsync(AppServices services, string title, MediaKind kind,
        NotebookMediaDetails? details, IReadOnlyList<Dialogue>? dialogues = null)
    {
        var directory = Directory.CreateDirectory(Path.Combine(root.FullName, Guid.NewGuid().ToString("N"))).FullName;
        var snapshot = (new Notebook(Guid.NewGuid(), title, "en", "zh-Hant", dialogues ?? [], DateTimeOffset.UtcNow)
            { Kind = kind }).WithMediaDetails(details);
        await services.Notebooks.SaveAsync(directory, snapshot);
        var entry = new LibraryEntry(snapshot.NotebookId, title, directory, "en", "zh-Hant", DateTimeOffset.UtcNow)
        {
            Kind = snapshot.Kind, MediaDetails = snapshot.MediaDetails,
        };
        await services.Library.UpsertAsync(entry);
        return entry;
    }

    public void Dispose() => TestDirectory.Delete(root.FullName);
}
