namespace NootBook.Desktop.Services;

internal static class MediaExecutable
{
    internal static string? Find(string name)
    {
        if (Path.GetFileName(name) != name)
            return File.Exists(name) ? Path.GetFullPath(name) : null;

        if (OperatingSystem.IsWindows() && !Path.HasExtension(name))
            name += ".exe";
        var paths = (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator);
        return paths.Prepend(AppContext.BaseDirectory).Select(directory => directory.Trim().Trim('"'))
            .Where(Path.IsPathFullyQualified).Select(directory => Path.Combine(directory, name)).FirstOrDefault(File.Exists);
    }
}
