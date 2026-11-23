using NootBook.Application.Common;
using NootBook.Infrastructure.Media;

namespace NootBook.Tests.Infrastructure;

public sealed class PiperTtsServiceTests
{
    [Fact]
    public async Task SynthesizeAsync_ReusesCachedAudioAndUpdatesWhenVoiceConfigChanges()
    {
        var root = Directory.CreateTempSubdirectory("nootbook-piper-");
        try
        {
            var model = Path.Combine(root.FullName, "voice.onnx");
            var config = model + ".json";
            const string modelContent = "test model";
            const string text = "Hello.";
            await File.WriteAllTextAsync(model, modelContent);

            async Task<string> SeedCachedAudioAsync(string configContent)
            {
                await File.WriteAllTextAsync(config, configContent);
                var key = Sha256.OfText($"piper-v1|{Sha256.OfText(modelContent)}|{Sha256.OfText(configContent)}|en|1|{text}");
                var audio = Path.Combine(root.FullName, key + ".wav");
                await File.WriteAllBytesAsync(audio, [1]);
                return audio;
            }

            var executable = Path.Combine(root.FullName, "unused-piper");
            var original = await SeedCachedAudioAsync("{}");
            Assert.Equal(original, await new PiperTtsService(executable, model, root.FullName).SynthesizeAsync(text, "en", 1));
            Assert.Equal(original, await new PiperTtsService(executable, model, root.FullName).SynthesizeAsync(text, "en", 1));

            var updated = await SeedCachedAudioAsync("""{"length_scale":1}""");
            Assert.Equal(updated, await new PiperTtsService(executable, model, root.FullName).SynthesizeAsync(text, "en", 1));
        }
        finally
        {
            root.Delete(recursive: true);
        }
    }
}
