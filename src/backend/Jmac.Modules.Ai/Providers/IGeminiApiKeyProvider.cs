using Microsoft.Extensions.Options;

namespace Jmac.Modules.Ai.Providers;

/// <summary>
/// Resolves the current Gemini API key (configuration in the cloud build, or a Data Protection store in the local
/// edition). Returning a different key causes the Gemini client to be rebuilt without restarting the API.
/// </summary>
public interface IGeminiApiKeyProvider
{
    string? GetApiKey();
}

/// <summary>Result of testing a Gemini API key against the configured extraction model.</summary>
public sealed record GeminiKeyTestResult(bool Ok, string Status);

/// <summary>Tests a candidate Gemini API key with a minimal request without consuming user quota.</summary>
public interface IGeminiKeyTester
{
    Task<GeminiKeyTestResult> TestAsync(string apiKey, CancellationToken cancellationToken);
}

internal sealed class OptionsGeminiApiKeyProvider(IOptionsMonitor<AiOptions> options) : IGeminiApiKeyProvider
{
    public string? GetApiKey()
    {
        var key = options.CurrentValue.Gemini.ApiKey;
        return string.IsNullOrWhiteSpace(key) ? null : key.Trim();
    }
}
