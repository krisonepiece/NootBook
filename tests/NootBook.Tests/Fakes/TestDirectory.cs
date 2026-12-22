using System.Diagnostics;

namespace NootBook.Tests.Fakes;

/// <summary>Removes the temporary folders of tests that drive the desktop view models.</summary>
internal static class TestDirectory
{
    /// <summary>
    /// Deletes a folder, waiting for background work such as the due-count refresh, which the shell starts
    /// without awaiting and which can still hold a file open when a test ends. A file that stays open fails the test.
    /// </summary>
    internal static void Delete(string path, TimeSpan? timeout = null)
    {
        var limit = timeout ?? TimeSpan.FromSeconds(10);
        var elapsed = Stopwatch.StartNew();
        while (Directory.Exists(path))
        {
            try
            {
                Directory.Delete(path, recursive: true);
                return;
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException && elapsed.Elapsed < limit)
            {
                Thread.Sleep(50);
            }
        }
    }
}
