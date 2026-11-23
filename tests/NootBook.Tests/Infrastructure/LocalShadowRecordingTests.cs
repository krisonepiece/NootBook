using NootBook.Infrastructure.Media;

namespace NootBook.Tests.Infrastructure;

public sealed class LocalShadowRecordingTests
{
    [Theory]
    [InlineData(0, true)]
    [InlineData(0, false)]
    [InlineData(304, false)]
    public void StopReplacesExistingRecordingOnlyAfterSavingAudio(uint saveError, bool hasAudio)
    {
        var root = Path.Combine(Path.GetTempPath(), "NootBook.Tests", Guid.NewGuid().ToString("N"));
        var notebook = Guid.NewGuid();
        var dialogue = Guid.NewGuid();
        var original = new byte[] { 1 };
        var replacement = new byte[46];
        string? temporary = null;
        var commands = new List<string>();
        using var recording = new LocalShadowRecording(root, command =>
        {
            commands.Add(command.Split(' ')[0]);
            if (!command.StartsWith("save ", StringComparison.Ordinal))
                return 0;

            temporary = command.Split('"')[1];
            if (saveError == 0)
                File.WriteAllBytes(temporary, hasAudio ? replacement : new byte[44]);
            return saveError;
        });
        var destination = recording.GetPath(notebook, dialogue);
        try
        {
            recording.Start(notebook, dialogue);
            File.WriteAllBytes(destination, original);

            if (hasAudio)
                Assert.Equal(destination, recording.Stop());
            else
                Assert.Throws<IOException>(() => recording.Stop());

            Assert.NotNull(temporary);
            Assert.Equal(Path.TrimEndingDirectorySeparator(Path.GetTempPath()), Path.GetDirectoryName(temporary));
            Assert.False(File.Exists(temporary));
            Assert.Equal(hasAudio ? replacement : original, File.ReadAllBytes(destination));
            Assert.Equal(destination, Assert.Single(Directory.GetFiles(Path.GetDirectoryName(destination)!)));
            Assert.False(recording.IsRecording);
            Assert.Equal(new[] { "open", "set", "record", "stop", "save", "close" }, commands);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }
}
