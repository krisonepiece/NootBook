using NootBook.Domain.Media;

namespace NootBook.Desktop.ViewModels;

/// <summary>A series or course the notebook can join.</summary>
/// <param name="GroupId">Stable identifier used even when the name is shared by another group.</param>
/// <param name="GroupName">Displayed name of the series or course.</param>
/// <param name="Kind">Type of member accepted in this group.</param>
/// <param name="Caption">Optional information that identifies the group among matching names.</param>
public sealed record NotebookMediaGroupChoice(Guid GroupId, string GroupName, MediaKind Kind, string? Caption = null);
