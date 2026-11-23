using System.Diagnostics;

namespace NootBook.Desktop.Services;

internal static class DesktopDiagnostics
{
    internal static void Progress(string message) => Trace.WriteLine($"[NootBook] {message}");

    internal static void Failure(string message, Exception exception) =>
        Trace.WriteLine($"[NootBook] {message} ({exception.GetType().Name}){Environment.NewLine}{exception.StackTrace}");
}
