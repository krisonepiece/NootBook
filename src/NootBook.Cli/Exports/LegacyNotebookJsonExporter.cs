using NootBook.Domain.Notebooks;
using NootBook.Infrastructure.Persistence;

namespace NootBook.Cli.Exports;

/// <summary>
/// Legacy <c>generate --out</c> export: copies clips next to the JSON and rewrites audio paths relative to it.
/// </summary>
internal static class LegacyNotebookJsonExporter
{
    /// <summary>Writes <paramref name="notebook"/> to <paramref name="outputPath"/>, copying its audio to <paramref name="audioDirectory"/>.</summary>
    public static async Task ExportAsync(
        Notebook notebook, string workDirectory, string outputPath, string? audioDirectory, CancellationToken cancellationToken)
    {
        var outputDirectory = Path.GetDirectoryName(outputPath)!;
        var destinationDirectory = audioDirectory ?? Path.Combine(outputDirectory, Path.GetFileNameWithoutExtension(outputPath) + ".audio");
        var dialogues = notebook.Dialogues.Select(dialogue =>
        {
            if (dialogue.Audio is null)
            {
                return dialogue;
            }

            var source = Path.GetFullPath(Path.Combine(workDirectory, dialogue.Audio.Path));
            var destination = Path.Combine(destinationDirectory, Path.GetFileName(source));
            Directory.CreateDirectory(destinationDirectory);
            if (!string.Equals(source, destination, StringComparison.OrdinalIgnoreCase))
            {
                File.Copy(source, destination, overwrite: true);
            }

            var relative = Path.GetRelativePath(outputDirectory, destination).Replace('\\', '/');
            return dialogue.WithAudio(dialogue.Audio with { Path = relative });
        }).ToArray();

        await JsonFile.WriteAtomicAsync(outputPath, notebook with { Dialogues = dialogues }, cancellationToken);
    }
}
