using NootBook.Application.Library;
using NootBook.Application.Common;
using NootBook.Application.Notebooks.BuildNotebook;
using NootBook.Desktop.Services;
using NootBook.Domain.Common;
using NootBook.Domain.Media;
using NootBook.Domain.Notebooks;

namespace NootBook.Desktop.ViewModels;

public partial class MainWindowViewModel
{
    /// <summary>The existing series with this name (ignoring case), or a new series id when there is none.</summary>
    internal (Guid Id, string Name) ResolveSeries(string name)
    {
        name = name.Trim();
        var existing = GetMediaGroups(MediaKind.Series)
            .FirstOrDefault(choice => string.Equals(choice.GroupName, name, StringComparison.CurrentCultureIgnoreCase));
        return existing is null ? (Guid.NewGuid(), name) : (existing.GroupId, existing.GroupName);
    }

    /// <summary>Source and target language of the most recently opened notebook, for new imports.</summary>
    internal (string Source, string Target) RecentLanguages() =>
        RecentNotebook is { } recent ? (recent.SourceLanguage, recent.TargetLanguage) : ("en", "zh-Hant");

    internal Task ImportSeriesBatchAsync(NotebookGroupViewModel group, IReadOnlyList<SeriesBatchItem> items,
        string sourceLanguage, string targetLanguage, Action<SeriesBatchResult> report, CancellationToken token)
    {
        if (!group.IsSeries || CreateGroup((MediaKind.Series, group.Id)) is not { } current)
            throw new UiException("UiNotebookChanged");
        return ImportSeriesBatchAsync(group.Id, current.Title, items, sourceLanguage, targetLanguage, report, token);
    }

    /// <summary>Imports episodes into an existing series, or starts a new one when <paramref name="groupId"/> is unused.</summary>
    internal async Task ImportSeriesBatchAsync(Guid groupId, string groupName, IReadOnlyList<SeriesBatchItem> items,
        string sourceLanguage, string targetLanguage, Action<SeriesBatchResult> report, CancellationToken token)
    {
        groupName = CreateGroup((MediaKind.Series, groupId))?.Title ?? groupName.Trim();
        if (groupName.Length == 0)
            throw new UiException("UiNotebookNameRequired");
        sourceLanguage = LanguageTag.Normalize(sourceLanguage);
        targetLanguage = LanguageTag.Normalize(targetLanguage);
        var root = Path.GetFullPath(LocalApplicationStorage.GetPath("Notebooks"));
        var seen = new HashSet<(int? Season, int Episode)>();
        try
        {
            for (var index = 0; index < items.Count; index++)
            {
                token.ThrowIfCancellationRequested();
                var item = items[index];
                var destination = Path.Combine(root, Guid.NewGuid().ToString("N"));
                var registered = false;
                var ownsDestination = false;
                try
                {
                    var details = new NotebookMediaDetails(groupId, groupName, item.Season, item.Episode);
                    CheckGroupPosition(MediaKind.Series, details);
                    if (item.Episode is { } episode && seen.Contains((item.Season, episode)))
                        throw new UiException("UiSeriesBatchDuplicate");
                    if (item.Original is null && item.Translation is not null)
                        throw new UiException("UiNotebookTranslationNeedsOriginal");
                    if (item.Original is null && item.Video is null)
                        throw new UiException("UiSeriesBatchNeedsMaterial");
                    if (item.Video is not null && !File.Exists(item.Video))
                        throw new UiException("UiNewMediaMissing");
                    if (Directory.Exists(destination))
                        throw new IOException("The notebook work directory already exists.");

                    ownsDestination = true;
                    var notebook = await PrepareSeriesMemberAsync(item, details, sourceLanguage, targetLanguage, destination, token);
                    await services.Library.UpsertAsync(LibraryEntry.For(notebook, destination, DateTimeOffset.UtcNow), token);
                    registered = true;
                    if (item.Episode is { } added)
                        seen.Add((item.Season, added));
                    if (item.Video is { } video && await RememberSeriesVideoAsync(notebook.NotebookId, video, token) is { } warning)
                        report(new(index, true, warning));
                    else
                        report(new(index, true, UiStrings.Get("UiSeriesBatchImported")));
                }
                catch (OperationCanceledException) when (token.IsCancellationRequested)
                {
                    throw;
                }
                catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentException or
                    FormatException or InvalidDataException or OverflowException or Microsoft.Data.Sqlite.SqliteException or UiException)
                {
                    report(new(index, registered, UiStrings.ErrorDetail(error)));
                }
                finally
                {
                    if (ownsDestination && !registered && Path.GetDirectoryName(destination) == root && Directory.Exists(destination))
                    {
                        try { Directory.Delete(destination, recursive: true); }
                        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
                        {
                            DesktopDiagnostics.Failure(UiStrings.Get("UiOperationFailed"), error);
                        }
                    }
                }
            }
        }
        finally
        {
            UpdateLibrary(await ListLibraryAsync(), null);
            RefreshOpenGroup();
        }
    }

    private Task<Notebook> PrepareSeriesMemberAsync(SeriesBatchItem item, NotebookMediaDetails details,
        string sourceLanguage, string targetLanguage, string directory, CancellationToken token)
    {
        if (item.Original is null)
            return Task.Run(() => services.CreateBuildHandler().CreateEmptyAsync(directory, item.Title, sourceLanguage,
                targetLanguage, token, MediaKind.Series, details), token);
        var request = new BuildNotebookRequest(new SubtitleInput(item.Original, sourceLanguage),
            item.Translation is null ? null : new SubtitleInput(item.Translation, targetLanguage), item.Title, directory)
        {
            ExplanationLanguage = targetLanguage, MediaPath = item.Video, MediaKind = MediaKind.Series, MediaDetails = details,
        };
        return Task.Run(() => services.CreateBuildHandler().PrepareAsync(request, token), token);
    }

    private static async Task<string?> RememberSeriesVideoAsync(Guid notebookId, string video, CancellationToken token)
    {
        if (!OperatingSystem.IsWindows())
            return null;
        try
        {
            var fingerprint = await Task.Run(() => Sha256.OfFileAsync(video, token), token);
            await LocalVideoLinks.RememberAsync(new(notebookId, Guid.Empty, video, fingerprint));
            return null;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or OperationCanceledException or System.Text.Json.JsonException)
        {
            DesktopDiagnostics.Failure(UiStrings.Get("UiSeriesBatchVideoLinkFailed"), error);
            return UiStrings.Get("UiSeriesBatchVideoLinkFailed");
        }
    }
}
