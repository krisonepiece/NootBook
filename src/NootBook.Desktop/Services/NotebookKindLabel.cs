using Avalonia.Data.Converters;
using NootBook.Domain.Media;

namespace NootBook.Desktop.Services;

/// <summary>Localized names shown for notebook types in desktop forms.</summary>
public static class NotebookKindLabel
{
    /// <summary>Converts a notebook type to its current localized label.</summary>
    public static IValueConverter Converter { get; } = new FuncValueConverter<MediaKind, string>(For);

    internal static string For(MediaKind kind) => UiStrings.Get(kind switch
    {
        MediaKind.Movie => "UiNotebookKindMovie",
        MediaKind.Series => "UiNotebookKindSeries",
        MediaKind.Course => "UiNotebookKindCourse",
        MediaKind.Mixed => "UiNotebookKindMixed",
        _ => "UiNotebookKindVideo",
    });
}
