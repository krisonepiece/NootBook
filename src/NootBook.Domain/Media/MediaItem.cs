namespace NootBook.Domain.Media;

/// <summary>The local media source of a notebook. Only the fingerprint is stored, never an absolute path.</summary>
/// <param name="Id">Stable media identifier.</param>
/// <param name="Title">Display title.</param>
/// <param name="Kind">Source organization.</param>
/// <param name="DurationMs">Normalized playback duration.</param>
/// <param name="Sha256">Full-file SHA-256 fingerprint.</param>
public sealed record MediaItem(Guid Id, string Title, MediaKind Kind, long DurationMs, string Sha256);
