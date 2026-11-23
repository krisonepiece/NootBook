using System.Text.RegularExpressions;
using NootBook.Application.Library;

namespace NootBook.Desktop.Services;

/// <summary>External searches opened only at the user's request.</summary>
internal static class CoverSearch
{
    internal static string SuggestedTitle(LibraryEntry entry)
    {
        var title = Regex.Replace(entry.Title, @"\bS\d{1,2}E\d{1,3}\b", "", RegexOptions.IgnoreCase).Trim(' ', '-', '_', '.');
        return title.Length > 0 ? title : entry.Category ?? entry.Title;
    }

    internal static Uri Url(string title) => new(
        "https://www.google.com/search?tbm=isch&q=" + Uri.EscapeDataString(title.Trim() + " poster"));
}
