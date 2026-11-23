namespace NootBook.Application.Analysis;

/// <summary>Encrypted, machine-local AI configuration, separate from shareable work data.</summary>
public interface IAiConfigurationStore
{
    /// <summary>Reads the active configuration, or null when no profile is active.</summary>
    /// <param name="cancellationToken">Cancels file access.</param>
    /// <returns>Decrypted configuration, or null when absent.</returns>
    Task<AiConfiguration?> LoadAsync(CancellationToken cancellationToken = default);

    /// <summary>Lists saved profiles without exposing their keys.</summary>
    Task<IReadOnlyList<AiProfile>> ListProfilesAsync(CancellationToken cancellationToken = default);

    /// <summary>Resolves unsaved form values for analysis without writing or activating a profile.</summary>
    Task<AiConfiguration> ResolveDraftAsync(Guid? id, string model, string? apiKey, AiProvider provider,
        string? endpoint, CancellationToken cancellationToken = default, AiAnalysisOptions? options = null);

    /// <summary>Creates or edits a profile. A null key preserves an existing credential.</summary>
    Task<Guid> SaveProfileAsync(Guid? id, string name, string model, string? apiKey,
        CancellationToken cancellationToken = default, AiProvider provider = AiProvider.Gemini, string? endpoint = null,
        AiAnalysisOptions? options = null, IReadOnlyList<string>? models = null);

    /// <summary>Uses the selected profile for subsequent analysis, or offline mode when null.</summary>
    Task ActivateProfileAsync(Guid? id, CancellationToken cancellationToken = default);

    /// <summary>Removes the selected profile and clears its active status if necessary.</summary>
    Task RemoveProfileAsync(Guid id, CancellationToken cancellationToken = default);
}

/// <summary>Display information for a saved AI profile. Credentials are excluded.</summary>
public sealed record AiProfile(Guid Id, string Name, string Model, bool IsActive,
    AiProvider Provider = AiProvider.Gemini, string? Endpoint = null, bool HasKey = true, AiAnalysisOptions? Options = null,
    IReadOnlyList<string>? AdditionalModels = null)
{
    /// <summary>All configured model IDs, with the default first.</summary>
    public IReadOnlyList<string> Models => [Model, .. AdditionalModels ?? []];
}
