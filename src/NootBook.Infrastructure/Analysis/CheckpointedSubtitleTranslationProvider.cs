using System.Text.Json;
using NootBook.Application.Analysis;
using NootBook.Application.Common;
using NootBook.Infrastructure.Persistence;

namespace NootBook.Infrastructure.Analysis;

/// <summary>Reuses completed translation and verification requests from a notebook's local work directory.</summary>
/// <param name="provider">The selected translation provider.</param>
/// <param name="directory">The notebook's work directory.</param>
/// <param name="identity">Non-secret identity of the selected profile, model and generation settings.</param>
public sealed class CheckpointedSubtitleTranslationProvider(ISubtitleTranslationProvider provider, string directory, string identity)
    : ISubtitleTranslationProvider
{
    private readonly string cache = Path.Combine(directory, ".subtitle-repair");

    /// <inheritdoc />
    public async Task<IReadOnlyList<SubtitleTranslationFix>> RepairAsync(SubtitleTranslationBatch batch, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        Directory.CreateDirectory(cache);
        var key = Sha256.OfText($"subtitle-repair-v1\n{identity}\n{JsonSerializer.Serialize(batch)}");
        var path = Path.Combine(cache, key + ".json");

        // Keep simultaneous previews from submitting duplicate requests from the same notebook.
        await using var checkpointLock = new FileStream(Path.Combine(cache, ".lock"), FileMode.OpenOrCreate,
            FileAccess.ReadWrite, FileShare.None);
        if (File.Exists(path))
        {
            try
            {
                var saved = await JsonFile.ReadAsync<SubtitleTranslationFix[]>(path, cancellationToken);
                if (IsCompleteResponse(batch, saved))
                    return saved;
            }
            catch (InvalidDataException)
            {
                // An unreadable individual checkpoint can be regenerated without losing other requests.
            }
        }

        cancellationToken.ThrowIfCancellationRequested();
        // Keep the usable items of a partly malformed response; fail only when nothing usable came back.
        var returned = await provider.RepairAsync(batch, cancellationToken);
        var fixes = UsableFixes(batch, returned);
        if (!IsCompleteResponse(batch, fixes) || (batch.DirectTranslation && fixes.Length == 0 && batch.Lines.Count > 0))
            throw new InvalidDataException("The model returned an invalid subtitle translation batch.");

        // Once the remote call has completed, keep the result even if the user just closed the preview.
        await JsonFile.WriteAtomicAsync(path, fixes, CancellationToken.None);
        return fixes;
    }

    private static SubtitleTranslationFix[] UsableFixes(SubtitleTranslationBatch batch, IReadOnlyList<SubtitleTranslationFix> fixes)
    {
        var available = batch.Lines.Select(line => line.Line).ToHashSet();
        return fixes.Where(fix => fix is not null && available.Contains(fix.Line) && IsUsable(batch, fix))
            .DistinctBy(fix => fix.Line).ToArray();
    }

    private static bool IsUsable(SubtitleTranslationBatch batch, SubtitleTranslationFix fix) =>
        fix.Kind is "realigned" or "supplemented" or "uncertain" &&
        !string.IsNullOrWhiteSpace(fix.Translation) && fix.Translation.Length <= 64_000 && fix.CueSequences is not null &&
        (!batch.DirectTranslation || (fix.Kind == "supplemented" && fix.CueSequences.Length == 0));

    // Cached checkpoints are trusted only if every item is valid and belongs to the batch.
    private static bool IsCompleteResponse(SubtitleTranslationBatch batch, IReadOnlyList<SubtitleTranslationFix> fixes)
    {
        var available = batch.Lines.Select(line => line.Line).ToHashSet();
        return fixes.All(fix => fix is not null && available.Remove(fix.Line) && IsUsable(batch, fix));
    }
}
