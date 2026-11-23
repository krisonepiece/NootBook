using System.Security.Cryptography;
using System.Text;

namespace NootBook.Application.Common;

/// <summary>SHA-256 helpers producing lower-case hex.</summary>
public static class Sha256
{
    /// <summary>Hashes UTF-8 text.</summary>
    public static string OfText(string text) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text))).ToLowerInvariant();

    /// <summary>Hashes a file by streaming it.</summary>
    public static async Task<string> OfFileAsync(string path, CancellationToken cancellationToken = default)
    {
        await using var stream = File.OpenRead(path);
        return Convert.ToHexString(await SHA256.HashDataAsync(stream, cancellationToken)).ToLowerInvariant();
    }
}
