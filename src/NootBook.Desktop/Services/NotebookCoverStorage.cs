using Avalonia.Media.Imaging;
using NootBook.Application.Common;

namespace NootBook.Desktop.Services;

/// <summary>App-owned copies of user-selected shelf covers.</summary>
internal static class NotebookCoverStorage
{
    private static readonly string Root = LocalApplicationStorage.GetPath("NotebookCovers");

    internal static string Import(string source)
    {
        if (new FileInfo(source).Length > 20 * 1024 * 1024)
            throw new UiException("UiCoverInvalid");
        using var stream = File.OpenRead(source);
        return Import(stream);
    }

    internal static string Import(Stream stream)
    {
        if (stream.CanSeek && stream.Length > 20 * 1024 * 1024)
            throw new UiException("UiCoverInvalid");
        Directory.CreateDirectory(Root);
        var path = Path.Combine(Root, Guid.NewGuid().ToString("N") + ".png");
        try
        {
            using var image = Bitmap.DecodeToWidth(stream, 576);
            image.Save(path, PngBitmapEncoderOptions.Default);
            return path;
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            Remove(path);
            DesktopDiagnostics.Failure("Could not import notebook cover.", exception);
            throw new UiException("UiCoverInvalid");
        }
    }

    internal static void Remove(string? path)
    {
        if (path is null || !string.Equals(Path.GetDirectoryName(Path.GetFullPath(path)),
                Path.GetFullPath(Root), StringComparison.OrdinalIgnoreCase))
            return;
        try { File.Delete(path); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }
}
