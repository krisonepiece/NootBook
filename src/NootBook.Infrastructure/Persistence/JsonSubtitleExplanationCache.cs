using NootBook.Application.Analysis;
using NootBook.Application.Common;

namespace NootBook.Infrastructure.Persistence;

/// <summary>Keeps explanations in <c>subtitle-explanations.json</c> inside the notebook folder. It is never packaged.</summary>
/// <param name="directory">Notebook work directory.</param>
public sealed class JsonSubtitleExplanationCache(string directory) : ISubtitleExplanationCache
{
    private const string FileName = "subtitle-explanations.json";
    private static readonly SemaphoreSlim Gate = new(1);
    private readonly string path = Path.Combine(directory, FileName);

    /// <inheritdoc />
    public async Task<SubtitleExplanation?> FindAsync(SubtitleExplanationRequest request, string model,
        CancellationToken cancellationToken = default) =>
        (await ReadAsync(cancellationToken)).GetValueOrDefault(Key(request, model));

    /// <inheritdoc />
    public async Task SaveAsync(SubtitleExplanationRequest request, string model, SubtitleExplanation explanation,
        CancellationToken cancellationToken = default)
    {
        await Gate.WaitAsync(cancellationToken);
        try
        {
            var entries = await ReadAsync(cancellationToken);
            entries[Key(request, model)] = explanation;
            await JsonFile.WriteAtomicAsync(path, entries, cancellationToken);
        }
        finally
        {
            Gate.Release();
        }
    }

    private async Task<Dictionary<string, SubtitleExplanation>> ReadAsync(CancellationToken cancellationToken)
    {
        if (!File.Exists(path))
            return [];
        try
        {
            return await JsonFile.ReadAsync<Dictionary<string, SubtitleExplanation>>(path, cancellationToken);
        }
        catch (Exception exception) when (exception is InvalidDataException or System.Text.DecoderFallbackException)
        {
            // A damaged cache only costs a new request.
            return [];
        }
    }

    private static string Key(SubtitleExplanationRequest request, string model) => Sha256.OfText(string.Join('\u001f',
        model, request.SourceLanguage, request.TargetLanguage, request.Selection, request.Sentence,
        request.PreviousLine ?? "", request.NextLine ?? ""));
}
