namespace NootBook.Application.Common;

/// <summary>Resolves NootBook's per-user data paths and environment settings.</summary>
public static class LocalApplicationStorage
{
    /// <summary>Returns a path in <c>NOOTBOOK_DATA_DIRECTORY</c>, or in the user's local NootBook folder.</summary>
    public static string GetPath(string itemName) => GetSetting("DATA_DIRECTORY") is { Length: > 0 } directory
        ? Path.Combine(Path.GetFullPath(directory), itemName)
        : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "NootBook", itemName);

    /// <summary>Reads a <c>NOOTBOOK_</c> environment setting.</summary>
    public static string? GetSetting(string name) => Environment.GetEnvironmentVariable($"NOOTBOOK_{name}");
}
