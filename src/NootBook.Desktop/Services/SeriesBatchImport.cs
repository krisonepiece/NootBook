namespace NootBook.Desktop.Services;

internal sealed record SeriesBatchItem(string Title, int? Season, int? Episode, string? Video, string? Original, string? Translation);

internal sealed record SeriesBatchResult(int Index, bool Imported, string Message);
