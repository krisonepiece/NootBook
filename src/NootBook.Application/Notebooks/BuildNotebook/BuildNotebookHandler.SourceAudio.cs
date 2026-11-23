using NootBook.Application.Media;
using NootBook.Application.Persistence;
using NootBook.Domain.Dialogues;
using NootBook.Domain.Media;
using NootBook.Domain.Notebooks;

namespace NootBook.Application.Notebooks.BuildNotebook;

/// <summary>A verified source and its temporary audio sample, to be confirmed before any clips change.</summary>
public sealed record SourceAudioPreview(Guid NotebookId, Guid? SourceId, long Revision, string VideoPath, string VideoHash,
    int PaddingMs, int DialogueCount, ExtractedAudio Sample);

public sealed partial class BuildNotebookHandler
{
    /// <summary>Previews the first subtitle clip using the requested source video and padding.</summary>
    public async Task<SourceAudioPreview> PreviewSourceAudioAsync(string directory, Guid? sourceId, string videoPath,
        int paddingMs, CancellationToken cancellationToken = default)
    {
        await using var workLock = Lock(directory);
        var context = await PrepareSourceAudioAsync(directory, sourceId, videoPath, paddingMs, cancellationToken);
        var range = context.Dialogues[0].Range.Pad(paddingMs, context.Media.Info.DurationMs);
        var output = Path.Combine(Path.GetTempPath(), $"nootbook-source-preview-{Guid.NewGuid():N}.opus");
        try
        {
            var sample = await extractor.ExtractAsync(new(videoPath, range, context.Request.AudioTrack, context.Request.AudioFormat, output),
                cancellationToken);
            if (Math.Abs(sample.DurationMs - range.Duration.TotalMilliseconds) > ClipDurationToleranceMs)
                throw new InvalidDataException("The audio sample did not match the expected duration.");
            return new(context.Notebook.NotebookId, sourceId, context.Notebook.Revision, videoPath, context.Media.Sha256,
                paddingMs, context.Dialogues.Length, sample);
        }
        catch
        {
            File.Delete(output);
            throw;
        }
    }

    /// <summary>Recuts the scope confirmed in the audio preview without touching other sources or cards.</summary>
    public async Task<Notebook> RecutSourceAudioAsync(string directory, SourceAudioPreview plan,
        Action<string>? progress = null, CancellationToken cancellationToken = default)
    {
        await using var workLock = Lock(directory);
        var context = await PrepareSourceAudioAsync(directory, plan.SourceId, plan.VideoPath, plan.PaddingMs, cancellationToken);
        var notebook = context.Notebook;
        if (notebook.NotebookId != plan.NotebookId || notebook.Revision != plan.Revision ||
            !string.Equals(context.Media.Sha256, plan.VideoHash, StringComparison.OrdinalIgnoreCase))
            throw new IOException("The subtitles or video changed. Preview the audio again.");

        var state = new WorkState { NotebookId = notebook.NotebookId, Request = context.Request };
        var updatedLines = context.Dialogues.ToArray();
        await ExtractAudioAsync(context.Request, state, context.Media, context.Dialogues, 0, updatedLines, progress,
            cancellationToken, persistCheckpoint: false);
        var byId = updatedLines.ToDictionary(dialogue => dialogue.Id);
        var source = context.Source;
        var mediaId = source is null ? notebook.Media?.Id ?? MediaId(notebook.NotebookId) : source.Media?.Id ?? MediaId(source.Id);
        var media = new MediaItem(mediaId,
            source?.Title ?? notebook.Title, source?.Kind ?? notebook.Kind, context.Media.Info.DurationMs, context.Media.Sha256);
        var updated = notebook with
        {
            Media = source is null ? media : notebook.Media,
            Sources = source is null ? notebook.Sources : notebook.Sources.Select(item => item.Id == source.Id
                ? item with { Media = media } : item).ToArray(),
            Dialogues = notebook.Dialogues.Select(dialogue => byId.GetValueOrDefault(dialogue.Id, dialogue)).ToArray(),
            Revision = checked(notebook.Revision + 1),
        };
        await notebooks.SaveAsync(directory, updated, cancellationToken);
        return updated;
    }

    private async Task<SourceAudioContext> PrepareSourceAudioAsync(string directory, Guid? sourceId, string videoPath,
        int paddingMs, CancellationToken cancellationToken)
    {
        if (paddingMs is < 0 or > BuildNotebookRequest.MaxPaddingMs)
            throw new ArgumentOutOfRangeException(nameof(paddingMs));
        var notebook = await notebooks.LoadAsync(directory, cancellationToken)
            ?? throw new FileNotFoundException("The saved notebook was not found.");
        var source = sourceId is null || sourceId == Guid.Empty
            ? notebook.Sources.SingleOrDefault()
            : notebook.Sources.FirstOrDefault(item => item.Id == sourceId) ?? throw new InvalidDataException("The media source changed.");
        var dialogues = notebook.Dialogues.Where(dialogue => source is null || source.DialogueOrigins.ContainsKey(dialogue.Id))
            .OrderBy(dialogue => dialogue.Start).ThenBy(dialogue => dialogue.End).ToArray();
        if (dialogues.Length == 0)
            throw new InvalidDataException("The source has no subtitles to recut.");

        var request = new BuildNotebookRequest(new(Path.Combine(directory, "source.srt"), notebook.SourceLanguage),
            null, notebook.Title, directory)
        {
            MediaPath = Path.GetFullPath(videoPath),
            MediaKind = source?.Kind ?? notebook.Kind,
            PaddingMs = paddingMs,
        }.Normalize();
        var media = await PrepareMediaAsync(request, dialogues, null, cancellationToken)
            ?? throw new InvalidDataException("The video could not be opened.");
        var previousHash = (source is null ? notebook.Media : source.Media)?.Sha256;
        if (!string.IsNullOrEmpty(previousHash) && !string.Equals(previousHash, media.Sha256, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("This video differs from the linked source. Choose the original video before recutting.");
        return new(notebook, source, dialogues, request, media);
    }

    private sealed record SourceAudioContext(Notebook Notebook, NotebookSource? Source, Dialogue[] Dialogues,
        BuildNotebookRequest Request, PreparedMedia Media);
}
