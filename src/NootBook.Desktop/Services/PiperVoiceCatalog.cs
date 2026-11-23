using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;

using NootBook.Application.Common;

namespace NootBook.Desktop.Services;

internal sealed record PiperVoice(string Id, string Language, string LanguageName, string ModelPath, string ConfigPath,
    long ModelBytes, long ConfigBytes, string ModelHash, string ConfigHash);

internal static class PiperVoiceCatalog
{
    private static readonly Uri BaseUri = new("https://huggingface.co/rhasspy/piper-voices/resolve/main/");
    private static readonly HttpClient Client = new() { Timeout = TimeSpan.FromMinutes(10) };
    private static readonly string Root = LocalApplicationStorage.GetPath("PiperVoices");

    internal static async Task<PiperVoice[]> LoadAsync(CancellationToken token)
    {
        var bytes = await Client.GetByteArrayAsync(new Uri(BaseUri, "voices.json"), token);
        using var json = JsonDocument.Parse(bytes);
        var voices = new List<PiperVoice>();
        foreach (var row in json.RootElement.EnumerateObject())
        {
            if (!Regex.IsMatch(row.Name, @"\A[a-zA-Z0-9_-]{1,100}\z"))
                continue;
            var value = row.Value;
            var language = value.GetProperty("language");
            var code = language.GetProperty("code").GetString();
            if (code is null || !Regex.IsMatch(code, @"\A[a-zA-Z0-9_-]{1,30}\z"))
                continue;
            var files = value.GetProperty("files");
            var model = files.EnumerateObject().FirstOrDefault(file => file.Name.EndsWith("/" + row.Name + ".onnx", StringComparison.Ordinal));
            if (model.Equals(default(JsonProperty)) || !Regex.IsMatch(model.Name, @"\A(?:[a-zA-Z0-9_.-]+/)+[a-zA-Z0-9_.-]+\z") ||
                model.Name.Split('/').Any(part => part is "." or "..") ||
                !files.TryGetProperty(model.Name + ".json", out var config))
                continue;
            voices.Add(new(row.Name, code.Replace('_', '-'), language.GetProperty("name_native").GetString() ?? code,
                model.Name, model.Name + ".json", model.Value.GetProperty("size_bytes").GetInt64(), config.GetProperty("size_bytes").GetInt64(),
                model.Value.GetProperty("md5_digest").GetString() ?? "", config.GetProperty("md5_digest").GetString() ?? ""));
        }
        return voices.OrderBy(voice => voice.Id, StringComparer.Ordinal).ToArray();
    }

    internal static string ModelFile(string id) => Path.Combine(Root, id, id + ".onnx");

    internal static string[] ListDownloaded() => Directory.Exists(Root)
        ? Directory.EnumerateDirectories(Root)
            .Select(Path.GetFileName)
            .OfType<string>()
            .Where(id => Regex.IsMatch(id, @"\A[a-zA-Z0-9_-]{1,100}\z") && LocalSpeechSettings.HasModelFiles(ModelFile(id)))
            .ToArray()
        : [];

    internal static async Task<string> InstallAsync(PiperVoice voice, IProgress<double> progress, CancellationToken token)
    {
        Directory.CreateDirectory(Root);
        var model = ModelFile(voice.Id);
        var target = Path.GetDirectoryName(model)!;
        if (LocalSpeechSettings.HasModelFiles(model))
            return model;

        var staging = Path.Combine(Root, ".download-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(staging);
        try
        {
            var stagedModel = Path.Combine(staging, voice.Id + ".onnx");
            await DownloadAsync(voice.ModelPath, stagedModel, voice.ModelBytes, voice.ModelHash, progress, token);
            await DownloadAsync(voice.ConfigPath, stagedModel + ".json", voice.ConfigBytes, voice.ConfigHash, null, token);
            token.ThrowIfCancellationRequested();
            try
            {
                Directory.Move(staging, target);
            }
            catch (IOException) when (Directory.Exists(target))
            {
                // An incomplete installation can leave a directory with only one file.
                if (!LocalSpeechSettings.HasModelFiles(model))
                {
                    File.Move(stagedModel, model, overwrite: true);
                    File.Move(stagedModel + ".json", model + ".json", overwrite: true);
                }
            }
            return model;
        }
        finally
        {
            if (Directory.Exists(staging))
                Directory.Delete(staging, recursive: true);
        }
    }

    private static async Task DownloadAsync(string remote, string local, long size, string hash, IProgress<double>? progress, CancellationToken token)
    {
        if (size is <= 0 or > 500 * 1024 * 1024 || hash.Length != 32)
            throw new InvalidDataException("The voice package has invalid size or checksum information.");
        using var response = await Client.GetAsync(new Uri(BaseUri, remote), HttpCompletionOption.ResponseHeadersRead, token);
        response.EnsureSuccessStatusCode();
        await using var input = await response.Content.ReadAsStreamAsync(token);
        await using var output = File.Create(local);
        using var digest = IncrementalHash.CreateHash(HashAlgorithmName.MD5);
        var buffer = new byte[65536];
        long total = 0;
        int count;
        while ((count = await input.ReadAsync(buffer, token)) > 0)
        {
            if ((total += count) > size)
                throw new InvalidDataException("The voice package exceeds the size listed in the catalog.");
            digest.AppendData(buffer, 0, count);
            await output.WriteAsync(buffer.AsMemory(0, count), token);
            progress?.Report(100d * total / size);
        }
        if (total != size || !Convert.ToHexString(digest.GetHashAndReset()).Equals(hash, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("The voice package download is incomplete. Try again.");
    }
}
