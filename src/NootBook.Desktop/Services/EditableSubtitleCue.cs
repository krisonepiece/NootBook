using System.Globalization;
using System.Net;
using CommunityToolkit.Mvvm.ComponentModel;
using NootBook.Domain.Subtitles;

namespace NootBook.Desktop.Services;

internal sealed partial class EditableSubtitleCue(SubtitleCue cue) : ObservableObject
{
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Range))]
    public partial string Start { get; set; } = FormatTime(cue.Start, '.');

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Range))]
    public partial string End { get; set; } = FormatTime(cue.End, '.');

    [ObservableProperty]
    public partial string Text { get; set; } = cue.Text;

    public string Range => $"#{cue.Sequence}  {Start} – {End}";

    // List items use this as their accessible name.
    public override string ToString() => $"{Range} {Text}";

    internal string? ToSrt(int sequence)
    {
        if (!TryReadTime(Start, out var start) || !TryReadTime(End, out var end) ||
            end <= start || string.IsNullOrWhiteSpace(Text))
            return null;

        var lines = Text.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n')
            .Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        var content = WebUtility.HtmlEncode(string.Join('\n', lines));
        return FormattableString.Invariant($"{sequence}\n{FormatTime(start, ',')} --> {FormatTime(end, ',')}\n{content}");
    }

    private static string FormatTime(TimeSpan time, char separator) =>
        FormattableString.Invariant($"{time.Ticks / TimeSpan.TicksPerHour:00}:{time.Minutes:00}:{time.Seconds:00}{separator}{time.Milliseconds:000}");

    private static bool TryReadTime(string? input, out TimeSpan time)
    {
        time = default;
        if (input?.Trim().Split(':') is not [var hours, var minutes, var secondFraction] ||
            secondFraction.Split(['.', ',']) is not [var seconds, var milliseconds] ||
            minutes.Length != 2 || seconds.Length != 2 || milliseconds.Length != 3 ||
            !long.TryParse(hours, NumberStyles.None, CultureInfo.InvariantCulture, out var h) ||
            !int.TryParse(minutes, NumberStyles.None, CultureInfo.InvariantCulture, out var m) || m > 59 ||
            !int.TryParse(seconds, NumberStyles.None, CultureInfo.InvariantCulture, out var s) || s > 59 ||
            !int.TryParse(milliseconds, NumberStyles.None, CultureInfo.InvariantCulture, out var ms))
            return false;

        try
        {
            time = TimeSpan.FromMilliseconds(checked(h * 3_600_000L + m * 60_000L + s * 1000L + ms));
            return true;
        }
        catch (OverflowException) { return false; }
    }
}
