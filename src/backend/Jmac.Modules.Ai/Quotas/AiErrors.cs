using Jmac.SharedKernel.Results;

namespace Jmac.Modules.Ai.Quotas;

/// <summary>The errors of the AI features (codes the clients translate).</summary>
internal static class AiErrors
{
    /// <summary>Whose limit was reached: <c>user</c> (the per-user daily quota) or <c>provider</c> (the shared one).</summary>
    public const string ScopeDetail = "scope";

    public static readonly Error Disabled =
        Error.Unavailable("ai_disabled", "AI features are switched off.");

    public static readonly Error Refused =
        Error.Unprocessable("ai_refused", "The AI model refused to process this content.");

    public static readonly Error Unavailable =
        Error.Unavailable("ai_unavailable", "The AI provider is not available right now; try again later.");

    public static readonly Error InvalidResponse =
        Error.Unavailable("ai_invalid_response", "The AI model returned a result that could not be used; try again.");

    /// <summary>The daily quota (the user's or the shared provider limit) is used up until <paramref name="resetsAt"/>.</summary>
    public static Error QuotaExhausted(string scope, DateTimeOffset resetsAt, DateTimeOffset now)
    {
        var retryAfter = (int)Math.Ceiling(Math.Max(0, (resetsAt - now).TotalSeconds));
        return new Error(
            "ai_quota_exhausted",
            scope == "user"
                ? "Your daily AI quota is used up; it resets at the time in availableAt."
                : "The shared daily AI limit is used up; it resets at the time in availableAt.",
            ErrorType.TooManyRequests,
            new Dictionary<string, object?>
            {
                [Error.RetryAfterDetail] = retryAfter,
                ["availableAt"] = resetsAt,
                [ScopeDetail] = scope,
            });
    }
}
