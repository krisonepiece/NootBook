using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using System.Text;
using NootBook.Application.Common;
using NootBook.Application.Media;

namespace NootBook.Infrastructure.Media;

/// <summary>Uses an externally installed Piper CLI and a local voice model.</summary>
/// <param name="executable">Piper CLI or Python executable.</param>
/// <param name="modelPath">Local Piper voice model.</param>
/// <param name="cacheDirectory">Local synthesized audio directory.</param>
/// <param name="usePythonModule">Run Piper as an isolated Python module of the app-managed runtime, from its install folder.</param>
public sealed class PiperTtsService(string executable, string modelPath, string cacheDirectory, bool usePythonModule = false) : ITtsService
{
    private static readonly ConcurrentDictionary<string, (ModelFiles Files, string ModelHash, string ConfigHash)> ModelHashes =
        new(OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal);

    private readonly record struct FileStamp(long Length, DateTime Modified, DateTime Created)
    {
        internal static FileStamp Read(string path)
        {
            var file = new FileInfo(path);
            return new(file.Length, file.LastWriteTimeUtc, file.CreationTimeUtc);
        }
    }

    private readonly record struct ModelFiles(FileStamp Model, FileStamp Config)
    {
        internal static ModelFiles Read(string path) => new(FileStamp.Read(path), FileStamp.Read(path + ".json"));
    }

    /// <inheritdoc />
    public async Task<string> SynthesizeAsync(string text, string language, double speed, CancellationToken cancellationToken = default)
    {
        if (!File.Exists(modelPath) || !File.Exists(modelPath + ".json"))
            throw new FileNotFoundException("Select a Piper .onnx model with its .onnx.json configuration in the same folder.");
        if (string.IsNullOrWhiteSpace(text) || !double.IsFinite(speed) || speed is < 0.5 or > 2)
            throw new ArgumentException("Speech synthesis requires text and a speed between 0.5 and 2.");

        cancellationToken.ThrowIfCancellationRequested();
        var (modelHash, configHash) = await GetModelHashesAsync(Path.GetFullPath(modelPath), cancellationToken);
        var speedKey = speed.ToString("R", CultureInfo.InvariantCulture);
        Directory.CreateDirectory(cacheDirectory);
        var target = Path.Combine(cacheDirectory, Sha256.OfText($"piper-v1|{modelHash}|{configHash}|{language}|{speedKey}|{text}") + ".wav");
        if (File.Exists(target))
            return target;

        var temporary = $"{target}.{Guid.NewGuid():N}.wav";
        using var process = new Process
        {
            StartInfo = new ProcessStartInfo(executable)
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardInput = true,
                RedirectStandardError = true,
                StandardInputEncoding = new UTF8Encoding(false),
            },
        };
        if (usePythonModule)
        {
            foreach (var argument in new[] { "-I", "-X", "utf8", "-m", "piper" })
                process.StartInfo.ArgumentList.Add(argument);
            // The app-managed runtime: Piper finds the Chinese g2pW model under its working directory, and the
            // tokenizer that g2pW loads was cached there when Chinese support was installed.
            if (Path.GetDirectoryName(Path.GetFullPath(executable)) is { } install)
            {
                process.StartInfo.WorkingDirectory = install;
                foreach (var (key, value) in PiperRuntimeInstaller.HuggingFaceEnvironment(install, offline: true))
                    if (value is null)
                        process.StartInfo.Environment.Remove(key);
                    else
                        process.StartInfo.Environment[key] = value;
            }
        }
        foreach (var argument in new[] { "--model", modelPath, "--output_file", temporary, "--length_scale",
            (1 / speed).ToString("R", CultureInfo.InvariantCulture) })
            process.StartInfo.ArgumentList.Add(argument);

        try
        {
            try
            {
                process.Start();
            }
            catch (System.ComponentModel.Win32Exception exception) when (exception.NativeErrorCode is 2 or 3)
            {
                if (executable != "piper")
                    throw new FileNotFoundException("The selected Piper executable was not found.", exception);

                process.StartInfo.FileName = OperatingSystem.IsWindows() ? "py" : "python3";
                process.StartInfo.ArgumentList.Insert(0, "piper");
                process.StartInfo.ArgumentList.Insert(0, "-m");
                try { process.Start(); }
                catch (System.ComponentModel.Win32Exception fallback) when (fallback.NativeErrorCode is 2 or 3)
                {
                    throw new FileNotFoundException("Piper or Python was not found. Install Piper from speech settings.", fallback);
                }
            }
            using var stop = cancellationToken.Register(() =>
            {
                try { if (!process.HasExited) process.Kill(entireProcessTree: true); }
                catch (InvalidOperationException) { }
            });
            var errors = process.StandardError.ReadToEndAsync(cancellationToken);
            await process.StandardInput.WriteLineAsync(text.ReplaceLineEndings(" ").AsMemory(), cancellationToken);
            process.StandardInput.Close();
            await process.WaitForExitAsync(cancellationToken);
            var detail = (await errors).Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).LastOrDefault();
            cancellationToken.ThrowIfCancellationRequested();
            if (process.ExitCode != 0 || !File.Exists(temporary) || new FileInfo(temporary).Length <= 44)
                throw new IOException($"Piper did not produce a playable WAV file (exit code {process.ExitCode}). Check the runtime and voice model." +
                    (detail is { Length: > 0 } ? $" {detail[..Math.Min(detail.Length, 300)]}" : ""));
            File.Move(temporary, target, overwrite: true);
            return target;
        }
        finally
        {
            File.Delete(temporary);
        }
    }

    private static async Task<(string ModelHash, string ConfigHash)> GetModelHashesAsync(string path, CancellationToken token)
    {
        var files = ModelFiles.Read(path);
        if (ModelHashes.TryGetValue(path, out var cached) && cached.Files == files)
            return (cached.ModelHash, cached.ConfigHash);

        var modelHash = await Sha256.OfFileAsync(path, token);
        var configHash = await Sha256.OfFileAsync(path + ".json", token);
        if (files != ModelFiles.Read(path))
            throw new IOException("The Piper model file changed while it was being read. Try again.");

        ModelHashes[path] = (files, modelHash, configHash);
        return (modelHash, configHash);
    }
}
