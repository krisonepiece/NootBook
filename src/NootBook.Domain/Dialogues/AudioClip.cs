namespace NootBook.Domain.Dialogues;

/// <summary>Audio slice cut from local media for one dialogue.</summary>
/// <param name="Path">Path relative to the notebook directory; never absolute.</param>
/// <param name="Sha256">Lower-case hex SHA-256 of the audio file.</param>
/// <param name="StartMs">Requested slice start (padding included).</param>
/// <param name="EndMs">Requested slice end (padding included).</param>
/// <param name="DurationMs">Duration measured by probing the written file.</param>
public sealed record AudioClip(string Path, string Sha256, long StartMs, long EndMs, long DurationMs);
