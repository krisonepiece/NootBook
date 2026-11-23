using System.Security.Cryptography;
using System.Text.Json;
using NootBook.Application.Common;
using NootBook.Application.Analysis;

namespace NootBook.Infrastructure.Analysis;

/// <summary>Windows CurrentUser DPAPI storage. The encrypted file cannot be used by another Windows account.</summary>
/// <param name="path">Encrypted file; defaults to the current user's local application data.</param>
public sealed class WindowsAiConfigurationStore(string? path = null) : IAiConfigurationStore
{
    private readonly string path = Path.GetFullPath(path ?? LocalApplicationStorage.GetPath("gemini-settings.dpapi"));

    /// <inheritdoc />
    public async Task<AiConfiguration?> LoadAsync(CancellationToken cancellationToken = default)
    {
        var settings = await ReadAsync(cancellationToken);
        var profile = settings.Profiles.Find(profile => profile.Id == settings.ActiveId);
        return profile is null ? null : new AiConfiguration(profile.Model, profile.ApiKey, profile.Name, profile.Provider, profile.Endpoint, profile.Options);
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<AiProfile>> ListProfilesAsync(CancellationToken cancellationToken = default)
    {
        var settings = await ReadAsync(cancellationToken);
        return settings.Profiles.Select(profile => new AiProfile(profile.Id, profile.Name, profile.Model,
            profile.Id == settings.ActiveId, profile.Provider, profile.Endpoint, !string.IsNullOrEmpty(profile.ApiKey),
            profile.Options, profile.AdditionalModels)).ToArray();
    }

    /// <inheritdoc />
    public async Task<AiConfiguration> ResolveDraftAsync(Guid? id, string model, string? apiKey, AiProvider provider,
        string? endpoint, CancellationToken cancellationToken = default, AiAnalysisOptions? options = null)
    {
        var existing = id is { } profileId ? FindProfile(await ReadAsync(cancellationToken), profileId) : null;
        return ResolveDraft(existing, model, apiKey, provider, endpoint, options);
    }

    /// <inheritdoc />
    public async Task<Guid> SaveProfileAsync(Guid? id, string name, string model, string? apiKey,
        CancellationToken cancellationToken = default, AiProvider provider = AiProvider.Gemini, string? endpoint = null,
        AiAnalysisOptions? options = null, IReadOnlyList<string>? models = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        name = name.Trim();
        if (name.Length > 80 || name.Any(char.IsControl))
        {
            throw new ArgumentException("Enter a profile name of 80 characters or fewer.");
        }

        await using var writeLock = AcquireWriteLock(cancellationToken);
        var settings = await ReadAsync(cancellationToken);
        if (settings.Profiles.Any(profile => profile.Id != id && string.Equals(profile.Name, name, StringComparison.OrdinalIgnoreCase)))
        {
            throw new ArgumentException("A profile with this name already exists. Choose a different name.");
        }

        var existing = id is { } profileId ? FindProfile(settings, profileId) : null;
        var configuration = ResolveDraft(existing, model, apiKey, provider, endpoint, options);
        var additionalModels = (models ?? (existing?.Provider == provider ? existing.AdditionalModels : null) ?? [])
            .Select(candidate => AiConfiguration.NormalizeModel(candidate, provider))
            .Where(candidate => candidate != configuration.Model).Distinct(StringComparer.Ordinal).ToArray();

        var updated = new StoredProfile(id ?? Guid.NewGuid(), name, configuration.Model, configuration.GetApiKey(), provider,
            provider is AiProvider.Ollama or AiProvider.OpenAICompatible ? configuration.Endpoint.AbsoluteUri : null,
            configuration.Options, additionalModels);
        if (existing is null)
        {
            if (settings.Profiles.Count == 0)
            {
                settings = settings with { ActiveId = updated.Id };
            }

            settings.Profiles.Add(updated);
        }
        else
        {
            settings.Profiles[settings.Profiles.IndexOf(existing)] = updated;
        }

        await WriteAsync(settings, cancellationToken);
        return updated.Id;
    }

    /// <inheritdoc />
    public async Task ActivateProfileAsync(Guid? id, CancellationToken cancellationToken = default)
    {
        await using var writeLock = AcquireWriteLock(cancellationToken);
        var settings = await ReadAsync(cancellationToken);
        if (id is { } profileId)
        {
            _ = FindProfile(settings, profileId);
        }

        await WriteAsync(settings with { ActiveId = id }, cancellationToken);
    }

    /// <inheritdoc />
    public async Task RemoveProfileAsync(Guid id, CancellationToken cancellationToken = default)
    {
        await using var writeLock = AcquireWriteLock(cancellationToken);
        var settings = await ReadAsync(cancellationToken);
        settings.Profiles.Remove(FindProfile(settings, id));
        await WriteAsync(settings with { ActiveId = settings.ActiveId == id ? null : settings.ActiveId }, cancellationToken);
    }

    private static StoredProfile FindProfile(StoredSettings settings, Guid id) =>
        settings.Profiles.Find(profile => profile.Id == id)
            ?? throw new InvalidOperationException("The profile was not found. Reopen AI Settings.");

    private static AiConfiguration ResolveDraft(StoredProfile? existing, string model, string? apiKey, AiProvider provider,
        string? endpoint, AiAnalysisOptions? options)
    {
        if (existing is not null && apiKey is null && existing.ApiKey.Length > 0)
        {
            var previous = new AiConfiguration(existing.Model, existing.ApiKey, existing.Name, existing.Provider, existing.Endpoint);
            var destination = AiConfiguration.ResolveEndpoint(provider, endpoint);
            if (previous.Provider != provider || previous.Endpoint != destination)
            {
                throw new ArgumentException("When changing the provider or endpoint, enter the new API key or clear it if the service allows unauthenticated requests.");
            }
        }

        return new AiConfiguration(model, apiKey?.Trim() ?? existing?.ApiKey ?? "", provider: provider, endpoint: endpoint,
            options: options ?? existing?.Options);
    }

    private FileStream AcquireWriteLock(CancellationToken cancellationToken)
    {
        if (!OperatingSystem.IsWindows())
        {
            throw new PlatformNotSupportedException("Encrypted AI profiles are only supported with Windows user encryption.");
        }

        cancellationToken.ThrowIfCancellationRequested();
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        return new FileStream(path + ".lock", FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
    }

    private async Task<StoredSettings> ReadAsync(CancellationToken cancellationToken)
    {
        if (!OperatingSystem.IsWindows())
        {
            throw new PlatformNotSupportedException("Encrypted AI profiles are only supported with Windows user encryption.");
        }

        byte[] encrypted;
        try
        {
            await using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
            encrypted = new byte[checked((int)stream.Length)];
            await stream.ReadExactlyAsync(encrypted, cancellationToken);
        }
        catch (Exception exception) when (exception is FileNotFoundException or DirectoryNotFoundException)
        {
            return new StoredSettings(null, []);
        }

        var plaintext = ProtectedData.Unprotect(encrypted, null, DataProtectionScope.CurrentUser);
        try
        {
            var settings = JsonSerializer.Deserialize<StoredSettings>(plaintext);
            if (settings?.Profiles is null ||
                settings.Profiles.Any(profile => profile is null || profile.Id == Guid.Empty || string.IsNullOrWhiteSpace(profile.Name)) ||
                settings.Profiles.Select(profile => profile.Id).Distinct().Count() != settings.Profiles.Count ||
                (settings.ActiveId is { } id && settings.Profiles.All(profile => profile.Id != id)))
            {
                throw new InvalidDataException("The saved AI profile data is invalid.");
            }

            return settings;
        }
        finally
        {
            CryptographicOperations.ZeroMemory(plaintext);
        }
    }

    private async Task WriteAsync(StoredSettings settings, CancellationToken cancellationToken)
    {
        if (!OperatingSystem.IsWindows())
        {
            throw new PlatformNotSupportedException("Encrypted AI profiles are only supported with Windows user encryption.");
        }

        var plaintext = JsonSerializer.SerializeToUtf8Bytes(settings);
        byte[] encrypted;
        try
        {
            encrypted = ProtectedData.Protect(plaintext, null, DataProtectionScope.CurrentUser);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(plaintext);
        }

        var temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            await using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                await stream.WriteAsync(encrypted, cancellationToken);
                await stream.FlushAsync(cancellationToken);
                stream.Flush(flushToDisk: true);
            }

            cancellationToken.ThrowIfCancellationRequested();
            File.Move(temporary, path, overwrite: true);
        }
        finally
        {
            File.Delete(temporary);
        }
    }
    private sealed record StoredProfile(Guid Id, string Name, string Model, string ApiKey,
        AiProvider Provider = AiProvider.Gemini, string? Endpoint = null, AiAnalysisOptions? Options = null,
        string[]? AdditionalModels = null);
    private sealed record StoredSettings(Guid? ActiveId, List<StoredProfile> Profiles);
}
