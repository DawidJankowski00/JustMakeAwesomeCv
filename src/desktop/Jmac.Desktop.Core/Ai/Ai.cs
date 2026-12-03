using Jmac.Desktop.Core.Offers;
using Jmac.Desktop.Core.Settings;

namespace Jmac.Desktop.Core.Ai;

/// <summary>Where the AI runs: the server (default, from the daily quota) or Claude Code on this computer.</summary>
public enum AiProvider
{
    Server,
    ClaudeCode,
}

/// <summary>The fields read from an offer's text, and who read them (shown next to the result).</summary>
public sealed record ExtractedOffer(string? Title, string? Company, string? Location, WorkMode WorkMode, AiProvider Provider, string? Model);

/// <summary>Reads an offer's fields from its text with one provider.</summary>
/// <remarks>
/// The server provider throws the API's cases (<see cref="Users.ApiUnavailableException"/> for its limit or no server,
/// <see cref="Users.ApiRejectedException"/>, <see cref="Users.SessionExpiredException"/>); the local one also throws
/// <see cref="LocalAiException"/>.
/// </remarks>
public interface IOfferReader
{
    Task<ExtractedOffer> ExtractAsync(string text, string? url, CancellationToken cancellationToken);
}

/// <summary>What went wrong with Claude Code on this computer (the code is a text key's last part).</summary>
public sealed class LocalAiException(string code, string message, Exception? inner = null) : Exception(message, inner)
{
    public const string NotInstalled = "notInstalled";
    public const string NotSignedIn = "notSignedIn";
    public const string TimedOut = "timedOut";
    public const string InvalidAnswer = "invalidAnswer";
    public const string Failed = "failed";

    public string Code { get; } = code;
}

public enum LocalAiState
{
    NotInstalled,
    NotSignedIn,

    /// <summary>Works, but its version is outside the tested range (its output may have changed).</summary>
    Untested,
    Ready,
    Failed,
}

public sealed record LocalAiStatus(LocalAiState State, string? Version, string? Path);

/// <summary>Claude Code on this computer: is it there, which version, is it signed in.</summary>
public interface ILocalAi : IOfferReader
{
    /// <summary>
    /// Finds it, reads its version and makes one short call (a few tokens of the user's Claude account). Nothing is saved: the
    /// settings page checks the program typed there before the user saves it.
    /// </summary>
    /// <param name="program">The program to check; null: found automatically, as when none is chosen.</param>
    /// <param name="cancellationToken">Stops the check.</param>
    Task<LocalAiStatus> CheckAsync(string? program, CancellationToken cancellationToken);
}

/// <summary>An answer of Claude Code on this computer, in the schema it was asked for, and its model when it says.</summary>
public sealed record LocalAnswer(System.Text.Json.JsonElement Output, string? Model);

/// <summary>Claude Code on this computer as a model without tools; the caller has its answer checked by the API.</summary>
public interface ILocalModel
{
    /// <exception cref="LocalAiException">It is not there, not signed in, or did not answer in the schema.</exception>
    Task<LocalAnswer> AnswerAsync(string system, string user, string schema, CancellationToken cancellationToken);
}

/// <summary>The AI settings of this computer.</summary>
public sealed class AiSettings(ISettingsStore store)
{
    private const string ProviderKey = "ai.provider";
    private const string ClaudePathKey = "ai.claudePath";

    public async Task<AiProvider> GetProviderAsync(CancellationToken cancellationToken) =>
        Enum.TryParse<AiProvider>(await store.GetAsync(ProviderKey, cancellationToken), out var provider) && Enum.IsDefined(provider) ? provider : AiProvider.Server;

    public Task SetProviderAsync(AiProvider provider, CancellationToken cancellationToken) =>
        store.SetAsync(ProviderKey, provider == AiProvider.Server ? null : provider.ToString(), cancellationToken);

    /// <summary>The Claude Code program chosen by the user; null: found on the PATH.</summary>
    public Task<string?> GetClaudePathAsync(CancellationToken cancellationToken) => store.GetAsync(ClaudePathKey, cancellationToken);

    public Task SetClaudePathAsync(string? path, CancellationToken cancellationToken) =>
        store.SetAsync(ClaudePathKey, string.IsNullOrWhiteSpace(path) ? null : path.Trim(), cancellationToken);
}

/// <summary>Reads offers with the provider chosen in the settings, or the server when asked (after a local failure).</summary>
public sealed class OfferAi(AiSettings settings, IOfferReader server, ILocalAi local)
{
    public async Task<ExtractedOffer> ExtractAsync(string text, string? url, bool onServer, CancellationToken cancellationToken)
    {
        var reader = !onServer && await settings.GetProviderAsync(cancellationToken) == AiProvider.ClaudeCode ? (IOfferReader)local : server;
        return await reader.ExtractAsync(text, url, cancellationToken);
    }
}

/// <summary>Status of the user's Gemini API key in the local API (never carries the key itself).</summary>
public sealed record GeminiKeyStatus(bool Available, bool Configured, int DailyRequestQuota);

public enum GeminiKeyTestState
{
    Ok,
    NotConfigured,
    InvalidKey,
    RateLimited,

    /// <summary>No connection to Gemini (or it timed out).</summary>
    Unavailable,

    /// <summary>Gemini does not offer the configured model to this key (404).</summary>
    ModelUnavailable,

    /// <summary>The free API is not offered where the user is.</summary>
    RegionUnsupported,

    /// <summary>Gemini refused the request itself, not the key (another 400).</summary>
    RequestRejected,

    /// <summary>Gemini failed to answer (5xx, or an answer that is not Gemini's).</summary>
    ProviderError,
}

public sealed record GeminiKeyTestResult(bool Ok, GeminiKeyTestState State);

/// <summary>Manages the user's Gemini API key stored in the local API.</summary>
public interface IGeminiKeyClient
{
    Task<GeminiKeyStatus> GetAsync(CancellationToken cancellationToken);

    Task<GeminiKeyStatus> SaveAsync(string? apiKey, CancellationToken cancellationToken);

    Task<GeminiKeyTestResult> TestAsync(string? apiKey, CancellationToken cancellationToken);
}
