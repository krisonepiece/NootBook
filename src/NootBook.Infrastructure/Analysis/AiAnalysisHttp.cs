using System.Collections.Concurrent;
using System.Globalization;
using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using NootBook.Application.Analysis;

namespace NootBook.Infrastructure.Analysis;

internal static partial class AiAnalysisHttp
{
    /// <summary>Attempts for rate limits, server errors and dropped connections.</summary>
    internal const int MaxAttempts = 8;

    /// <summary>Longest server-requested wait that is honoured automatically.</summary>
    internal static readonly TimeSpan MaxServerWait = TimeSpan.FromMinutes(5);

    private static readonly TimeSpan MaxBackoff = TimeSpan.FromSeconds(60);
    private static readonly TimeSpan MaxPacing = TimeSpan.FromSeconds(30);
    private const int MaxResponseBytes = 4 * 1024 * 1024;
    private const int MaxErrorBytes = 16 * 1024;

    // Spacing between requests to one endpoint. Grows after a rate limit and decays after successes, so batches
    // stop arriving faster than the account's quota allows without a user-facing requests-per-minute setting.
    private static readonly ConcurrentDictionary<string, Pacer> Pacers = new(StringComparer.Ordinal);

    internal static async Task<byte[]> SendAsync(HttpClient httpClient, Uri endpoint, string payload, string provider,
        TimeSpan requestTimeout, Action<HttpRequestMessage> configureHeaders, CancellationToken cancellationToken)
    {
        if (Encoding.UTF8.GetByteCount(payload) > 1024 * 1024)
        {
            throw new InvalidDataException("This subtitle batch was not sent because it exceeds the text limit. Reduce the batch size and try again.");
        }

        var pacer = Pacers.GetOrAdd(endpoint.GetLeftPart(UriPartial.Path), _ => new Pacer());
        await pacer.WaitTurnAsync(provider, cancellationToken);
        for (var attempt = 0; ; attempt++)
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(requestTimeout);
            TimeSpan retryDelay;
            string reason;
            try
            {
                using var request = new HttpRequestMessage(HttpMethod.Post, endpoint);
                configureHeaders(request);
                request.Content = new StringContent(payload, Encoding.UTF8, "application/json");
                using var response = await httpClient.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, timeout.Token);
                if (response.IsSuccessStatusCode)
                {
                    pacer.Succeeded();
                    if (response.Content.Headers.ContentType?.MediaType == "text/html")
                    {
                        throw new InvalidDataException("The endpoint returned a web page. Use the inference API URL, such as one ending in /v1 or /v1/chat/completions.");
                    }

                    var json = await ReadBoundedResponseAsync(response.Content, provider, timeout.Token);
                    return json;
                }

                var status = response.StatusCode;
                if (!IsTransient(status))
                {
                    if (status == HttpStatusCode.Forbidden && provider == "OpenAICompatible" &&
                        await IsWorkspaceAccessDeniedAsync(response.Content, timeout.Token))
                    {
                        throw new IOException("OpenAI-compatible HTTP 403 (cross_tenant_access_denied): The gateway denied access to this workspace. Check the workspace path and use an API key authorized for it.");
                    }

                    cancellationToken.ThrowIfCancellationRequested();
                    throw ProviderError(status, provider, overloaded: false);
                }

                var error = await ReadErrorTextAsync(response.Content, timeout.Token);
                if (status == HttpStatusCode.TooManyRequests)
                {
                    pacer.RateLimited();
                    if (IsQuotaExhausted(error))
                    {
                        throw new IOException($"{provider} HTTP 429: The daily quota or account credit is used up. Automatic retries stopped. Completed batches were saved. Resume after the quota resets or switch to another model or key.");
                    }
                }

                if (attempt == MaxAttempts - 1)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    throw ProviderError(status, provider, IsOverloaded(status, error));
                }

                var hint = ServerRetryDelay(response, error);
                if (hint > MaxServerWait)
                {
                    throw new IOException($"{provider} HTTP {(int)status}: The server requested a wait of {Math.Ceiling(hint.Value.TotalMinutes)} minutes, more than the automatic limit of {MaxServerWait.TotalMinutes:0} minutes. Completed batches were saved. Resume later.");
                }

                retryDelay = hint ?? Backoff(attempt, status == HttpStatusCode.TooManyRequests);
                reason = status == HttpStatusCode.TooManyRequests ? "rate limit reached (HTTP 429)"
                    : IsOverloaded(status, error) ? $"the model is overloaded by high demand (HTTP {(int)status})"
                    : $"server busy (HTTP {(int)status})";
            }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
                throw new TimeoutException($"The {provider} request timed out. The server may have processed and billed it. Check before resuming.");
            }
            catch (HttpRequestException exception) when (exception.HttpRequestError == HttpRequestError.SecureConnectionError)
            {
                throw new IOException($"Could not establish a TLS connection to {provider}. Check the server certificate, certificate chain, and Windows trust settings.");
            }
            catch (HttpRequestException) when (attempt < 2)
            {
                // A refused or dropped connection was not processed by the server, so it is safe to try again.
                retryDelay = Backoff(attempt, rateLimited: false);
                reason = "connection failed";
            }
            catch (HttpRequestException)
            {
                throw new IOException($"Could not connect to {provider}. Completed batches were saved. Check the network and resume manually.");
            }

            if (retryDelay < TimeSpan.Zero)
                retryDelay = TimeSpan.Zero;
            AiRequestActivity.Report(
                $"{provider}: {reason}. Retrying in {Math.Ceiling(retryDelay.TotalSeconds):0} s (attempt {attempt + 2}/{MaxAttempts}).");
            await Task.Delay(retryDelay, cancellationToken);
        }
    }

    // Exponential backoff with jitter. Server errors start at 4 s so the attempts span about four minutes: an
    // overloaded model (Gemini HTTP 503 "high demand") usually recovers within minutes, not within half a minute.
    internal static TimeSpan Backoff(int attempt, bool rateLimited)
    {
        var baseMs = (rateLimited ? 2000 : 4000) * Math.Pow(2, attempt);
        var delay = TimeSpan.FromMilliseconds(baseMs + Random.Shared.Next(0, 1000));
        return delay > MaxBackoff ? MaxBackoff : delay;
    }

    /// <summary>Reads the wait a server asks for, from standard and provider-specific headers or the error body.</summary>
    internal static TimeSpan? ServerRetryDelay(HttpResponseMessage response, string errorText)
    {
        if (response.Headers.RetryAfter is { } retryAfter)
        {
            if (retryAfter.Delta is { } delta)
                return delta;
            if (retryAfter.Date is { } date)
                return date - DateTimeOffset.UtcNow;
        }

        if (Header(response, "retry-after-ms") is { } ms &&
            double.TryParse(ms, NumberStyles.Float, CultureInfo.InvariantCulture, out var milliseconds) && milliseconds >= 0)
            return TimeSpan.FromMilliseconds(milliseconds);

        // Gemini: google.rpc.RetryInfo { "retryDelay": "37s" } in the error body.
        var match = RetryDelayField().Match(errorText);
        if (match.Success && double.TryParse(match.Groups[1].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var seconds))
            return TimeSpan.FromSeconds(seconds);

        // OpenAI: x-ratelimit-reset-requests / -tokens such as "1s", "6m0s" or "250ms".
        TimeSpan? reset = null;
        foreach (var name in new[] { "x-ratelimit-reset-requests", "x-ratelimit-reset-tokens" })
        {
            if (Header(response, name) is { } value && ParseDuration(value) is { } parsed && (reset is null || parsed > reset))
                reset = parsed;
        }

        return reset;
    }

    private static string? Header(HttpResponseMessage response, string name) =>
        response.Headers.TryGetValues(name, out var values) ? values.FirstOrDefault()?.Trim() : null;

    internal static TimeSpan? ParseDuration(string value)
    {
        var parts = DurationPart().Matches(value);
        if (parts.Count == 0 || string.Concat(parts.Select(p => p.Value)) != value)
            return null;
        double ms = 0;
        foreach (Match part in parts)
        {
            var amount = double.Parse(part.Groups[1].Value, CultureInfo.InvariantCulture);
            ms += part.Groups[2].Value switch { "h" => amount * 3_600_000, "m" => amount * 60_000, "s" => amount * 1000, _ => amount };
        }

        return TimeSpan.FromMilliseconds(ms);
    }

    // Daily quotas and exhausted credit do not recover within a retry window.
    internal static bool IsQuotaExhausted(string errorText) =>
        errorText.Contains("insufficient_quota", StringComparison.Ordinal) ||
        (errorText.Contains("PerDay", StringComparison.Ordinal) && !errorText.Contains("PerMinute", StringComparison.Ordinal));

    private static async Task<string> ReadErrorTextAsync(HttpContent content, CancellationToken token)
    {
        try
        {
            await using var stream = await content.ReadAsStreamAsync(token);
            var buffer = new byte[MaxErrorBytes];
            var length = await stream.ReadAtLeastAsync(buffer, buffer.Length, false, token);
            return Encoding.UTF8.GetString(buffer, 0, length);
        }
        catch (Exception exception) when (exception is IOException or HttpRequestException)
        {
            return "";
        }
    }

    [GeneratedRegex(@"""retryDelay""\s*:\s*""(\d+(?:\.\d+)?)s""")]
    private static partial Regex RetryDelayField();

    [GeneratedRegex(@"(\d+(?:\.\d+)?)(ms|h|m|s)")]
    private static partial Regex DurationPart();

    private sealed class Pacer
    {
        private readonly SemaphoreSlim gate = new(1, 1);
        private TimeSpan interval = TimeSpan.Zero;
        private DateTimeOffset next = DateTimeOffset.MinValue;

        public async Task WaitTurnAsync(string provider, CancellationToken cancellationToken)
        {
            await gate.WaitAsync(cancellationToken);
            try
            {
                var wait = next - DateTimeOffset.UtcNow;
                if (wait > TimeSpan.Zero)
                {
                    if (wait >= TimeSpan.FromSeconds(2))
                        AiRequestActivity.Report($"{provider}: pacing requests to stay under the rate limit. Next request in {Math.Ceiling(wait.TotalSeconds):0} s.");
                    await Task.Delay(wait, cancellationToken);
                }

                next = DateTimeOffset.UtcNow + interval;
            }
            finally
            {
                gate.Release();
            }
        }

        public void RateLimited()
        {
            lock (gate)
            {
                interval = TimeSpan.FromTicks(Math.Min(MaxPacing.Ticks, Math.Max(TimeSpan.FromSeconds(2).Ticks, interval.Ticks * 2)));
            }
        }

        public void Succeeded()
        {
            lock (gate)
            {
                interval = interval < TimeSpan.FromMilliseconds(250) ? TimeSpan.Zero : interval * 0.85;
            }
        }
    }

    // Gemini answers 503 UNAVAILABLE "This model is currently experiencing high demand"; other providers say "overloaded".
    internal static bool IsOverloaded(HttpStatusCode status, string errorText) =>
        status == HttpStatusCode.ServiceUnavailable ||
        ((int)status >= 500 && (errorText.Contains("high demand", StringComparison.OrdinalIgnoreCase) ||
            errorText.Contains("overloaded", StringComparison.OrdinalIgnoreCase)));

    private static bool IsTransient(HttpStatusCode status) =>
        status is HttpStatusCode.RequestTimeout or HttpStatusCode.TooManyRequests || (int)status is >= 500 and <= 599;

    private static async Task<bool> IsWorkspaceAccessDeniedAsync(HttpContent content, CancellationToken token)
    {
        if (content.Headers.ContentType?.MediaType != "application/json" || content.Headers.ContentLength > 8192)
            return false;

        try
        {
            await using var stream = await content.ReadAsStreamAsync(token);
            var buffer = new byte[8193];
            var length = await stream.ReadAtLeastAsync(buffer, buffer.Length, false, token);
            if (length == buffer.Length)
                return false;

            using var document = JsonDocument.Parse(buffer.AsMemory(0, length));
            return document.RootElement.ValueKind == JsonValueKind.Object &&
                document.RootElement.TryGetProperty("error", out var error) &&
                error.ValueKind == JsonValueKind.String && error.GetString() == "cross_tenant_access_denied";
        }
        catch (Exception exception) when (exception is JsonException or IOException or HttpRequestException ||
            (exception is OperationCanceledException && token.IsCancellationRequested))
        {
            return false;
        }
    }

    private static IOException ProviderError(HttpStatusCode status, string provider, bool overloaded) => new(status switch
    {
        _ when overloaded => $"{provider} HTTP {(int)status}: The model is overloaded by high demand on the provider's side. Automatic retries did not get through. Completed batches were saved. Try again in a few minutes or switch to another model.",
        >= HttpStatusCode.InternalServerError => $"{provider} HTTP {(int)status}: The server had a temporary error and retries were exhausted. Completed batches were saved. Try again in a few minutes.",
        HttpStatusCode.BadRequest => $"{provider} HTTP 400: The server rejected the request. Check the model parameters and output schema. Completed batches can be reused.",
        HttpStatusCode.Unauthorized => $"{provider} HTTP 401: Authentication failed. Check the API key or bearer token for this endpoint.",
        HttpStatusCode.Forbidden => $"{provider} HTTP 403: Access denied. Check authentication, routing, and permissions in the API or reverse proxy logs.",
        HttpStatusCode.NotFound => $"{provider} HTTP 404: The API path or model was not found. Check the endpoint, model ID, and API availability.",
        HttpStatusCode.MethodNotAllowed => $"{provider} HTTP 405: This path does not accept POST requests. Check the inference API URL.",
        HttpStatusCode.TooManyRequests => $"{provider} HTTP 429: A quota or rate limit was reached. Retry attempts were exhausted. Resume later.",
        _ => $"{provider} HTTP {(int)status}: Analysis failed. Check the model, account quota, and network settings. Completed batches can be reused.",
    });

    private static async Task<byte[]> ReadBoundedResponseAsync(HttpContent content, string provider, CancellationToken cancellationToken)
    {
        if (content.Headers.ContentLength > MaxResponseBytes)
        {
            throw new InvalidDataException($"The {provider} response exceeds the size limit.");
        }

        await using var stream = await content.ReadAsStreamAsync(cancellationToken);
        using var buffer = new MemoryStream();
        var chunk = new byte[8192];
        int count;
        while ((count = await stream.ReadAsync(chunk, cancellationToken)) > 0)
        {
            if (buffer.Length + count > MaxResponseBytes)
            {
                throw new InvalidDataException($"The {provider} response exceeds the size limit.");
            }

            buffer.Write(chunk, 0, count);
        }

        return buffer.ToArray();
    }
}
