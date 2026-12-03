namespace Jmac.Modules.Ai.Providers;

/// <summary>A Gemini model that can answer text (<c>generateContent</c>), as Gemini lists it for the key.</summary>
public sealed record GeminiModel(string Id, string DisplayName, int? InputTokenLimit, int? OutputTokenLimit, bool Thinking);

/// <summary>
/// The models of the stored key, or why there are none: <c>ok</c>, <c>not_configured</c> (no key), or a status of
/// the key test (<c>invalid_key</c>, <c>unavailable</c>, <c>provider_error</c>…).
/// </summary>
public sealed record GeminiModelList(string Status, IReadOnlyList<GeminiModel> Models);

/// <summary>Lists the Gemini models the stored key may use.</summary>
public interface IGeminiModels
{
    Task<GeminiModelList> ListAsync(CancellationToken cancellationToken);
}

/// <summary>Which listed models are offered: text models of the Gemini family only.</summary>
internal static class GeminiModelFilter
{
    /// <summary>Models that answer with something else than text, or need another API.</summary>
    private static readonly string[] NotText = ["tts", "image", "audio", "live", "embedding", "robotics", "computer-use", "veo", "imagen"];

    public static string? TextModelId(string? name, IEnumerable<string>? supportedActions)
    {
        if (name is null)
        {
            return null;
        }

        var id = name.StartsWith("models/", StringComparison.Ordinal) ? name["models/".Length..] : name;
        return id.StartsWith("gemini-", StringComparison.Ordinal)
            && supportedActions?.Contains("generateContent", StringComparer.Ordinal) == true
            && !NotText.Any(word => id.Contains(word, StringComparison.OrdinalIgnoreCase))
            ? id
            : null;
    }
}
