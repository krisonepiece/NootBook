using NootBook.Application.Library;

namespace NootBook.Desktop.ViewModels;

/// <summary>A category and its notebooks shown in the bookshelf.</summary>
public sealed record LibraryFolder(string Name, string? Category, IReadOnlyList<LibraryEntry> Notebooks)
{
    /// <inheritdoc />
    public override string ToString() => Name;
}
