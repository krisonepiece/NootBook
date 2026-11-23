namespace NootBook.Application.Analysis;

/// <summary>Machine-local provider configuration.</summary>
public sealed class AiConfiguration
{
    private readonly string apiKey;

    /// <summary>Default stable model; the user may select another structured-output Gemini model.</summary>
    public const string DefaultModel = "gemini-3.5-flash-lite";

    /// <summary>Creates validated configuration without exposing credentials through properties or ToString.</summary>
    /// <param name="model">Model identifier, not a URL or resource path.</param>
    /// <param name="apiKey">API key entered locally by the user.</param>
    /// <param name="profileName">Display name of the selected profile, if available.</param>
    /// <param name="provider">API protocol used by this profile.</param>
    /// <param name="endpoint">Full endpoint URL for Ollama or a compatible server.</param>
    /// <param name="options">Optional analysis settings for this profile.</param>
    public AiConfiguration(string model, string apiKey, string? profileName = null,
        AiProvider provider = AiProvider.Gemini, string? endpoint = null, AiAnalysisOptions? options = null)
    {
        Model = NormalizeModel(model, provider);

        ArgumentNullException.ThrowIfNull(apiKey);
        if (apiKey.Length == 0 && provider is not (AiProvider.Ollama or AiProvider.OpenAICompatible))
        {
            throw new ArgumentException("An API key is required.");
        }

        if (apiKey.Length > 1024 || apiKey.Any(c => c is < '!' or > '~'))
        {
            throw new ArgumentException("The API key must contain at most 1024 ASCII characters and no whitespace.");
        }

        this.apiKey = apiKey;
        ProfileName = profileName;
        Provider = provider;
        Options = options ?? new();
        Options.Validate(provider);
        Endpoint = ResolveEndpoint(provider, endpoint);
        if (apiKey.Length > 0 && Endpoint.Scheme == Uri.UriSchemeHttp && !Endpoint.IsLoopback)
        {
            throw new ArgumentException("API keys require an HTTPS endpoint or a loopback HTTP endpoint.");
        }
    }

    /// <summary>Validates and normalizes a model identifier for the given provider.</summary>
    public static string NormalizeModel(string model, AiProvider provider)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(model);
        var normalized = provider == AiProvider.Gemini ? ValidateModel(model) : model.Trim();
        if (normalized.Length > 200 || normalized.Any(c => char.IsWhiteSpace(c) || char.IsControl(c)))
            throw new ArgumentException("Enter a valid model ID.");
        return normalized;
    }

    /// <summary>Resolves the request URL from a full endpoint or compatible base URL.</summary>
    public static Uri ResolveEndpoint(AiProvider provider, string? endpoint) => provider switch
        {
            AiProvider.Gemini => new Uri("https://generativelanguage.googleapis.com/"),
            AiProvider.OpenAI => new Uri("https://api.openai.com/v1/chat/completions"),
            AiProvider.Claude => new Uri("https://api.anthropic.com/v1/messages"),
            AiProvider.Ollama => ValidateEndpoint(string.IsNullOrWhiteSpace(endpoint) ? DefaultOllamaEndpoint : endpoint),
            AiProvider.OpenAICompatible => ResolveCompatibleEndpoint(ValidateEndpoint(endpoint)),
            _ => throw new ArgumentOutOfRangeException(nameof(provider)),
        };

    /// <summary>Default endpoint for local Ollama.</summary>
    public const string DefaultOllamaEndpoint = "http://localhost:11434/api/chat";

    /// <summary>Selected model.</summary>
    public string Model { get; }

    /// <summary>Provider protocol.</summary>
    public AiProvider Provider { get; }

    /// <summary>Per-profile analysis settings.</summary>
    public AiAnalysisOptions Options { get; }

    /// <summary>Request destination.</summary>
    public Uri Endpoint { get; }

    /// <summary>Name of the selected profile.</summary>
    public string? ProfileName { get; }

    /// <summary>Retrieves credentials only for encrypted storage or an authenticated provider request.</summary>
    /// <returns>The API key. Do not log or serialize this value.</returns>
    public string GetApiKey() => apiKey;

    private static Uri ResolveCompatibleEndpoint(Uri uri)
    {
        var path = uri.AbsolutePath.TrimEnd('/');
        if (path.Length == 0 || path.EndsWith("/v1", StringComparison.Ordinal))
        {
            var target = path.Length == 0 ? "/v1/chat/completions" : path + "/chat/completions";
            return new UriBuilder(uri) { Path = target }.Uri;
        }

        return uri;
    }

    private static Uri ValidateEndpoint(string? value)
    {
        if (!Uri.TryCreate(value?.Trim(), UriKind.Absolute, out var uri) ||
            (uri.Scheme != Uri.UriSchemeHttps && uri.Scheme != Uri.UriSchemeHttp) ||
            string.IsNullOrEmpty(uri.Host) || uri.UserInfo.Length != 0 || uri.Query.Length != 0 || uri.Fragment.Length != 0)
        {
            throw new ArgumentException("Enter a complete HTTP or HTTPS endpoint without credentials, a query string, or a fragment.");
        }

        return uri;
    }

    /// <summary>Validates an identifier before it can enter the endpoint path or cache key.</summary>
    /// <param name="model">User-selected model.</param>
    /// <returns>The validated, trimmed identifier.</returns>
    public static string ValidateModel(string model)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(model);
        model = model.Trim();
        if (model.Length > 100 || !model.StartsWith("gemini-", StringComparison.Ordinal) ||
            model.Any(c => !char.IsAsciiLetterOrDigit(c) && c is not '-' and not '_' and not '.'))
        {
            throw new ArgumentException("Enter a Gemini model ID, such as gemini-3.5-flash-lite, instead of a URL.");
        }

        return model;
    }
}

/// <summary>Supported subtitle analysis protocols. Values are persisted in local settings.</summary>
public enum AiProvider
{
    /// <summary>Google Gemini generateContent.</summary>
    Gemini = 0,
    /// <summary>OpenAI Chat Completions.</summary>
    OpenAI = 1,
    /// <summary>Ollama native chat.</summary>
    Ollama = 2,
    /// <summary>Anthropic Messages.</summary>
    Claude = 3,
    /// <summary>User-specified OpenAI Chat Completions compatible server.</summary>
    OpenAICompatible = 4,
}
