using System.Globalization;

namespace NootBook.Desktop.Services;

/// <summary>Formats a material length in whole minutes, which is what learners plan a session around.</summary>
internal static class DurationLabel
{
    internal static string? For(long? milliseconds)
    {
        if (milliseconds is not > 0)
            return null;
        var minutes = (int)Math.Max(1, Math.Round(TimeSpan.FromMilliseconds(milliseconds.Value).TotalMinutes));
        return minutes < 60
            ? string.Format(CultureInfo.CurrentCulture, UiStrings.Get("UiDurationMinutes"), minutes)
            : string.Format(CultureInfo.CurrentCulture, UiStrings.Get("UiDurationHours"), minutes / 60, minutes % 60);
    }
}
