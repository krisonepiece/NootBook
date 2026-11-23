using NootBook.Application.Media;
using Avalonia.Controls;
using Avalonia.Platform.Storage;
using NootBook.Desktop.Services;

namespace NootBook.Desktop.Views;

internal static class MediaFilePicker
{
    internal static FilePickerFileType MediaFiles => new(UiStrings.Get("UiMediaFileType"))
    {
        Patterns = [.. MaterialPairing.VideoPatterns, "*.mp3", "*.wav", "*.m4a"],
    };

    public static async Task<string?> PickAsync(Control owner)
    {
        var storage = TopLevel.GetTopLevel(owner)?.StorageProvider;
        if (storage is null)
        {
            return null;
        }

        var files = await storage.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = UiStrings.Get("UiChooseMatchingMedia"),
            FileTypeFilter = [MediaFiles, FilePickerFileTypes.All],
        });
        return files is [var file] ? file.TryGetLocalPath() : null;
    }
}
