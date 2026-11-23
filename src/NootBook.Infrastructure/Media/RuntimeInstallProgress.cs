namespace NootBook.Infrastructure.Media;

/// <summary>The step a media runtime installation is performing.</summary>
public enum RuntimeInstallStage
{
    /// <summary>Downloading a pinned archive.</summary>
    Downloading,
    /// <summary>Unpacking the downloaded archive.</summary>
    Extracting,
    /// <summary>Installing packages that report no byte progress.</summary>
    InstallingPackages,
    /// <summary>Running the installed tool to confirm its version.</summary>
    Verifying
}

/// <summary>Progress of a media runtime installation.</summary>
/// <param name="Stage">The current step.</param>
/// <param name="Bytes">Bytes downloaded so far in the current step.</param>
/// <param name="TotalBytes">Expected download size, when known.</param>
public readonly record struct RuntimeInstallProgress(RuntimeInstallStage Stage, long Bytes = 0, long TotalBytes = 0)
{
    /// <summary>Completed fraction of the download, or <see langword="null"/> when the step has no measurable size.</summary>
    public double? Fraction => Stage == RuntimeInstallStage.Downloading && TotalBytes > 0
        ? Math.Clamp((double)Bytes / TotalBytes, 0, 1) : null;

    internal static IProgress<long>? Download(IProgress<RuntimeInstallProgress>? progress, long totalBytes) =>
        progress is null ? null
            : new InlineProgress<long>(bytes => progress.Report(new(RuntimeInstallStage.Downloading, bytes, totalBytes)));
}
