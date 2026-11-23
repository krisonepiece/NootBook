using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace NootBook.Infrastructure.Persistence;

/// <summary>Strict UTF-8 JSON file I/O with atomic replacement.</summary>
public static class JsonFile
{
    /// <summary>
    /// Shared options: camelCase, enums as strings, readable non-ASCII text (local files, never embedded in HTML),
    /// and read-only computed properties (e.g. <c>Range</c>) omitted.
    /// </summary>
    public static JsonSerializerOptions Options { get; } = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        IgnoreReadOnlyProperties = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        Converters = { new JsonStringEnumConverter() },
    };

    /// <summary>Reads and deserializes a file; invalid UTF-8 or JSON becomes <see cref="InvalidDataException"/>.</summary>
    public static async Task<T> ReadAsync<T>(string path, CancellationToken cancellationToken = default)
    {
        var text = await ReadUtf8Async(path, cancellationToken);
        try
        {
            return JsonSerializer.Deserialize<T>(text, Options) ?? throw new InvalidDataException($"{Path.GetFileName(path)} is empty.");
        }
        catch (JsonException exception)
        {
            throw new InvalidDataException($"{Path.GetFileName(path)} is not valid: {exception.Message}", exception);
        }
    }

    /// <summary>Reads a file as strict UTF-8 (optional BOM).</summary>
    /// <exception cref="DecoderFallbackException">The file is not valid UTF-8.</exception>
    public static async Task<string> ReadUtf8Async(string path, CancellationToken cancellationToken = default)
    {
        // Do not silently replace legacy-encoding bytes with U+FFFD.
        var data = await File.ReadAllBytesAsync(path, cancellationToken);
        return new UTF8Encoding(false, true).GetString(data).TrimStart('\uFEFF');
    }

    /// <summary>Serializes to a temporary file, flushes to disk, then replaces the target. A failure keeps the previous file.</summary>
    public static async Task WriteAtomicAsync<T>(string path, T value, CancellationToken cancellationToken = default)
    {
        var fullPath = Path.GetFullPath(path);
        Directory.CreateDirectory(Path.GetDirectoryName(fullPath)!);
        var temporary = $"{fullPath}.{Guid.NewGuid():N}.tmp";
        try
        {
            await using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                await JsonSerializer.SerializeAsync(stream, value, Options, cancellationToken);
                await stream.FlushAsync(cancellationToken);
                stream.Flush(flushToDisk: true);
            }

            cancellationToken.ThrowIfCancellationRequested();
            File.Move(temporary, fullPath, overwrite: true);
        }
        finally
        {
            if (File.Exists(temporary))
            {
                File.Delete(temporary);
            }
        }
    }
}
