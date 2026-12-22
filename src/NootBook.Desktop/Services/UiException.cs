using System.Globalization;

namespace NootBook.Desktop.Services;

// Keep diagnostic messages in English while resolving user-facing text in the selected language.
internal sealed class UiException(string key, string? labelKey = null, string? value = null, Exception? inner = null)
    : Exception(Format(key, labelKey, value, UiStrings.GetEnglish, CultureInfo.InvariantCulture), inner)
{
    internal string Key => key;

    internal string LocalizedMessage => Format(key, labelKey, value, UiStrings.Get, CultureInfo.CurrentCulture);

    private static string Format(string key, string? labelKey, string? value, Func<string, string> lookup, CultureInfo culture) =>
        string.Format(culture, lookup(key), labelKey is null ? value : lookup(labelKey));
}
