using NootBook.Application.Common;
using NootBook.Application.Media;
using NootBook.Infrastructure.Media;
using NootBook.Infrastructure.Persistence;

namespace NootBook.Desktop.Services;

internal sealed record SpeechSettings(string? Executable, string? Model, Dictionary<string, string>? Voices = null);

internal sealed class LocalSpeechSettings : ITtsService
{
    private static readonly string SettingsPath = LocalApplicationStorage.GetPath("speech-settings.json");
    private static readonly string CachePath = LocalApplicationStorage.GetPath("SpeechCache");
    private static readonly string PiperPath = LocalApplicationStorage.GetPath("PiperRuntime");
    private static readonly SemaphoreSlim CacheGate = new(1);

    internal static Task InstallPiperAsync(IProgress<RuntimeInstallProgress>? progress, CancellationToken token) =>
        PiperRuntimeInstaller.InstallAsync(PiperPath, progress, token);

    internal static Task InstallChineseSupportAsync(IProgress<RuntimeInstallProgress>? progress, CancellationToken token) =>
        PiperRuntimeInstaller.InstallChineseAsync(PiperPath, progress, token);

    /// <summary>Whether Chinese voices would run on the app-managed runtime before its Chinese support is installed.</summary>
    internal async Task<bool> NeedsChineseSupportAsync(CancellationToken token) =>
        FindPiper(await LoadAsync(token)) is { Python: true } && !PiperRuntimeInstaller.HasChineseSupport(PiperPath);

    internal async Task<bool> HasPiperAsync(CancellationToken token)
    {
        var settings = await LoadAsync(token);
        if (FindPiper(settings) is not null)
            return true;
        var python = MediaExecutable.Find(OperatingSystem.IsWindows() ? "py" : "python3");
        return python is not null && await PiperRuntimeInstaller.HasPythonModuleAsync(python, token);
    }

    internal static async Task<int> ClearCacheAsync()
    {
        await CacheGate.WaitAsync();
        try
        {
            if (!Directory.Exists(CachePath))
                return 0;
            var count = 0;
            foreach (var path in Directory.EnumerateFiles(CachePath, "*.wav"))
            {
                var name = Path.GetFileNameWithoutExtension(path);
                if (name.Length != 64 || !name.All(Uri.IsHexDigit))
                    continue;
                File.Delete(path);
                count++;
            }
            return count;
        }
        finally { CacheGate.Release(); }
    }

    public Task<SpeechSettings> LoadAsync(CancellationToken token = default) =>
        File.Exists(SettingsPath) ? JsonFile.ReadAsync<SpeechSettings>(SettingsPath, token) :
        Task.FromResult(new SpeechSettings(LocalApplicationStorage.GetSetting("PIPER"),
            LocalApplicationStorage.GetSetting("PIPER_MODEL")));

    public Task SaveAsync(SpeechSettings settings)
    {
        if (settings.Executable?.Trim() is { Length: > 0 } configured && MediaExecutable.Find(configured) is null)
            throw new UiException("UiPiperExecutableNotFound");
        if (!string.IsNullOrWhiteSpace(settings.Model))
            _ = CreateEngine(settings);
        return JsonFile.WriteAtomicAsync(SettingsPath, settings);
    }

    internal async Task SelectVoiceAsync(string language, string model, CancellationToken token)
    {
        if (!HasModelFiles(model))
            throw new UiException("UiSpeechModelFilesMissing");

        var settings = await LoadAsync(token);
        var voices = new Dictionary<string, string>(settings.Voices ?? [], StringComparer.OrdinalIgnoreCase) { [language] = model };
        await JsonFile.WriteAtomicAsync(SettingsPath, settings with { Voices = voices }, token);
    }

    public async Task<string> SynthesizeAsync(string text, string language, double speed, CancellationToken cancellationToken = default)
    {
        var settings = await LoadAsync(cancellationToken);
        var model = settings.Voices?.FirstOrDefault(pair => pair.Key.Equals(language, StringComparison.OrdinalIgnoreCase)).Value ??
            settings.Voices?.FirstOrDefault(pair => pair.Key.Split('-')[0].Equals(language.Split('-')[0], StringComparison.OrdinalIgnoreCase)).Value;
        // A Chinese voice chosen before Chinese support existed would fail inside Piper with a Python import error.
        if (language.Split('-')[0].Equals("zh", StringComparison.OrdinalIgnoreCase) && await NeedsChineseSupportAsync(cancellationToken))
            throw new UiException("UiChineseSupportMissing");
        return await SynthesizeWithCacheAsync(settings with { Model = model ?? settings.Model }, text, language, speed, cancellationToken);
    }

    internal async Task<string> PreviewAsync(string model, string text, string language, CancellationToken token)
    {
        var settings = await LoadAsync(token);
        return await SynthesizeWithCacheAsync(settings with { Model = model }, text, language, DesktopPreferences.Load().SpeechSpeed, token);
    }

    private static async Task<string> SynthesizeWithCacheAsync(SpeechSettings settings, string text, string language, double speed, CancellationToken token)
    {
        await CacheGate.WaitAsync(token);
        try { return await CreateEngine(settings).SynthesizeAsync(text, language, speed, token); }
        // The voice files were just checked, so the missing file is Piper itself.
        catch (FileNotFoundException exception) { throw new UiException("UiPiperMissing", inner: exception); }
        finally { CacheGate.Release(); }
    }

    internal static bool HasModelFiles(string model) =>
        string.Equals(Path.GetExtension(model), ".onnx", StringComparison.OrdinalIgnoreCase) &&
        File.Exists(model) && File.Exists(model + ".json");

    internal static PiperTtsService CreateEngine(SpeechSettings settings)
    {
        if (string.IsNullOrWhiteSpace(settings.Model))
            throw new UiException("UiSpeechVoiceMissing");

        var model = Path.GetFullPath(settings.Model.Trim());
        if (!HasModelFiles(model))
            throw new UiException("UiSpeechModelFilesMissing");

        var engine = FindPiper(settings);
        return new PiperTtsService(engine?.Path ?? "piper", model, CachePath, usePythonModule: engine?.Python == true);
    }

    private static (string Path, bool Python)? FindPiper(SpeechSettings settings)
    {
        if (settings.Executable?.Trim() is { Length: > 0 } configured && MediaExecutable.Find(configured) is { } external)
            return (external, false);
        if (PiperRuntimeInstaller.FindPython(PiperPath) is { } managed)
            return (managed, true);
        return MediaExecutable.Find("piper") is { } path ? (path, false) : null;
    }
}
