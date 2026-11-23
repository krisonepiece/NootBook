namespace NootBook.Application.Learning;

/// <summary>A private, stable source reference for a difficult sentence.</summary>
public sealed record DifficultDialogue(Guid NotebookId, Guid SourceId, Guid DialogueId, string Fingerprint);
