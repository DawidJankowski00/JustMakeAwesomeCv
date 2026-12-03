namespace Jmac.Modules.Ai.Providers;

/// <summary>
/// What Gemini said when it refused a request (its HTTP status, Google's <c>status</c> and its message without
/// the API key, shortened) and what that means for a key test.
/// </summary>
internal sealed record GeminiFailure(string TestStatus, string Message)
{
    private const int MaxMessageLength = 300;

    public static GeminiFailure Read(int statusCode, string? googleStatus, string? message, string apiKey)
    {
        var text = Redact(message ?? string.Empty, apiKey);
        return new GeminiFailure(TestStatusOf(statusCode, googleStatus, text), text);
    }

    /// <summary>The text without the key, at most <see cref="MaxMessageLength"/> characters.</summary>
    public static string Redact(string text, string apiKey)
    {
        ArgumentNullException.ThrowIfNull(text);
        var key = apiKey?.Trim();
        var redacted = string.IsNullOrEmpty(key) ? text : text.Replace(key, "[key]", StringComparison.Ordinal);
        return redacted.Length <= MaxMessageLength ? redacted : redacted[..MaxMessageLength] + "…";
    }

    private static string TestStatusOf(int statusCode, string? googleStatus, string message) => statusCode switch
    {
        401 or 403 => "invalid_key",

        // Google answers a wrong key with 400 INVALID_ARGUMENT "API key not valid. Please pass a valid API key."
        // (the client does not pass on the API_KEY_INVALID reason).
        400 when message.Contains("API key", StringComparison.OrdinalIgnoreCase) => "invalid_key",

        // The free tier is not offered where the user is ("User location is not supported for the API use").
        400 when googleStatus == "FAILED_PRECONDITION" => "region_unsupported",

        // Something in the request itself (the model's settings), not the key.
        404 => "model_unavailable",
        429 => "rate_limited",
        >= 500 => "provider_error",
        _ => "request_rejected",
    };
}
