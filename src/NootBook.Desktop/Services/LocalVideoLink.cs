using System.Text.Json;
using NootBook.Application.Common;
using NootBook.Infrastructure.Persistence;

namespace NootBook.Desktop.Services;

// Local paths stay out of teaching packs and learning backups.
internal sealed record LocalVideoLink(Guid NotebookId, Guid SourceId, string Path, string Sha256);

internal static class LocalVideoLinks
{
    private static readonly SemaphoreSlim WriteGate = new(1);
    private static readonly string DefaultPath = LocalApplicationStorage.GetPath("video-links.json");

    internal static LocalVideoLink? Find(Guid notebookId, Guid? sourceId = null, string? settingsPath = null)
    {
        try
        {
            return Load(settingsPath ?? DefaultPath).FirstOrDefault(link => link.NotebookId == notebookId &&
                (sourceId is null || link.SourceId == sourceId));
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or JsonException)
        {
            DesktopDiagnostics.Failure(UiStrings.Get("UiVideoResumeFailed"), exception);
            return null;
        }
    }

    internal static async Task RememberAsync(LocalVideoLink link, string? settingsPath = null)
    {
        settingsPath ??= DefaultPath;
        await WriteGate.WaitAsync();
        try
        {
            var otherLinks = Load(settingsPath).Where(item =>
                (item.NotebookId, item.SourceId) != (link.NotebookId, link.SourceId));
            await JsonFile.WriteAtomicAsync<LocalVideoLink[]>(settingsPath, [link, .. otherLinks]);
        }
        finally { WriteGate.Release(); }
    }

    private static LocalVideoLink[] Load(string path) => File.Exists(path)
        ? JsonSerializer.Deserialize<LocalVideoLink[]>(File.ReadAllText(path), JsonFile.Options) ?? []
        : [];
}
