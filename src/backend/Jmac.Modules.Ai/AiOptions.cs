using System.ComponentModel.DataAnnotations;
using Microsoft.Extensions.Options;

namespace Jmac.Modules.Ai;

/// <summary>
/// The <c>Ai</c> configuration section. Providers, models and their free-tier limits live only here,
/// never in code: model ids and limits change, so they are checked in Google AI Studio and updated in
/// configuration.
/// </summary>
public sealed class AiOptions
{
    public const string SectionName = "Ai";

    /// <summary>Global kill switch: when off, AI features answer <c>ai_disabled</c>, everything else works.</summary>
    public bool Enabled { get; set; } = true;

    /// <summary>
    /// IANA time zone in which the provider's daily limits reset (the Gemini API: midnight Pacific time).
    /// Per-user daily quotas use the same day, so both reset together.
    /// </summary>
    [Required]
    public string QuotaTimeZone { get; set; } = "America/Los_Angeles";

    /// <summary>
    /// Optional per-user daily AI request quota override (used by the local edition with a high default).
    /// When null, the user's database quota column applies.
    /// </summary>
    [Range(1, 100_000)]
    public int? UserDailyRequestQuota { get; set; }

    [ValidateObjectMembers]
    public GeminiOptions Gemini { get; set; } = new();

    /// <summary>Offer data extraction.</summary>
    [ValidateObjectMembers]
    public AiFeatureOptions Extraction { get; set; } = new();

    /// <summary>CV tailoring: choosing facts of the profile library for an offer.</summary>
    [ValidateObjectMembers]
    public AiFeatureOptions Tailoring { get; set; } = new();

    /// <summary>Describing a public repository as a project of the profile library.</summary>
    [ValidateObjectMembers]
    public AiFeatureOptions Projects { get; set; } = new();

    /// <summary>Proposing the other language (Polish or English) of a profile entry's text.</summary>
    [ValidateObjectMembers]
    public AiFeatureOptions Translation { get; set; } = new();

    /// <summary>Reads profile entries (with their quotes) from the text of a CV or LinkedIn PDF.</summary>
    [ValidateObjectMembers]
    public AiFeatureOptions Documents { get; set; } = new();
}

/// <summary>
/// Checks the whole section, nested objects included, at start-up: a zero limit or a negative timeout
/// must stop the API from starting instead of failing every AI request later.
/// </summary>
[OptionsValidator]
internal sealed partial class AiOptionsValidator : IValidateOptions<AiOptions>;

/// <summary>Connection to the Gemini API (the key comes from user secrets or a Container Apps secret).</summary>
public sealed class GeminiOptions
{
    /// <summary>API key of an AI Studio project; without one the Gemini provider is "not configured".</summary>
    public string? ApiKey { get; set; }

    /// <summary>Overrides the API address (tests point it at a local fake).</summary>
    public string? BaseUrl { get; set; }

    /// <summary>
    /// The Gemini API version: <c>v1beta</c>, where the <c>-latest</c> model aliases of the configuration exist (the
    /// SDK's own default, <c>v1</c>, does not know them).
    /// </summary>
    [Required]
    public string ApiVersion { get; set; } = "v1beta";

    [Range(1, 600)]
    public int TimeoutSeconds { get; set; } = 60;
}

/// <summary>Provider, model and limits of one AI feature.</summary>
public sealed class AiFeatureOptions
{
    /// <summary><c>Gemini</c>, or <c>Development</c> (a local stand-in, only in Development and tests).</summary>
    [Required]
    public string Provider { get; set; } = AiProviders.Gemini;

    [Required]
    public string Model { get; set; } = string.Empty;

    [Range(1, 65_536)]
    public int MaxOutputTokens { get; set; } = 2048;

    [Range(0, 2)]
    public float? Temperature { get; set; }

    /// <summary>Thinking token budget (0 switches thinking off on models that allow it; null keeps the default).</summary>
    [Range(0, 32_768)]
    public int? ThinkingBudget { get; set; }

    /// <summary>Provider limit: requests per minute for this model.</summary>
    [Range(1, 100_000)]
    public int RequestsPerMinute { get; set; } = 10;

    /// <summary>Provider limit: input + output tokens per minute for this model.</summary>
    [Range(1, 100_000_000)]
    public int TokensPerMinute { get; set; } = 250_000;

    /// <summary>Provider limit: requests per day for this model (shared by all users).</summary>
    [Range(1, 1_000_000)]
    public int RequestsPerDay { get; set; } = 250;

    /// <summary>Longest wait for a per-minute slot (or a provider retry delay) before answering "busy".</summary>
    [Range(0, 120)]
    public int MaxWaitSeconds { get; set; } = 20;
}

public static class AiProviders
{
    public const string Gemini = "Gemini";

    /// <summary>Answers without any external call; for local development and browser tests only.</summary>
    public const string Development = "Development";
}

/// <summary>Names of the AI features (usage rows, limits, messages).</summary>
public static class AiFeatures
{
    public const string Extraction = "extraction";

    public const string Tailoring = "tailoring";

    public const string Projects = "projects";

    public const string Translation = "translation";

    public const string Documents = "documents";
}
