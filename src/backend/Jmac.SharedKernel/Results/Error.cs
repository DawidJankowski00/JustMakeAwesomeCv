namespace Jmac.SharedKernel.Results;

/// <summary>Kind of failure; mapped to an HTTP status code at the API boundary.</summary>
public enum ErrorType
{
    Validation,
    NotFound,
    Conflict,
    PreconditionFailed,
    Forbidden,

    /// <summary>The request is valid but cannot be processed (e.g. the AI refused the content).</summary>
    Unprocessable,

    /// <summary>A quota or rate limit was reached; details may carry <c>retryAfter</c> in seconds.</summary>
    TooManyRequests,

    /// <summary>A feature or an upstream service is unavailable (switched off, not configured, down).</summary>
    Unavailable,
}

/// <summary>
/// An expected domain or application failure. <paramref name="Code"/> is stable and machine readable
/// (clients translate it), <paramref name="Message"/> is an English description for logs and developers.
/// </summary>
public sealed record Error(string Code, string Message, ErrorType Type, IReadOnlyDictionary<string, object?>? Details = null)
{
    public static Error NotFound(string code, string message) => new(code, message, ErrorType.NotFound);

    public static Error Conflict(string code, string message, IReadOnlyDictionary<string, object?>? details = null) =>
        new(code, message, ErrorType.Conflict, details);

    public static Error Validation(string code, string message) => new(code, message, ErrorType.Validation);

    public static Error PreconditionFailed(string code, string message) => new(code, message, ErrorType.PreconditionFailed);

    public static Error Unprocessable(string code, string message) => new(code, message, ErrorType.Unprocessable);

    /// <summary>A limit was reached; clients may try again after <paramref name="retryAfter"/>.</summary>
    public static Error TooManyRequests(string code, string message, TimeSpan? retryAfter = null) =>
        new(code, message, ErrorType.TooManyRequests, RetryAfterDetails(retryAfter));

    public static Error Unavailable(string code, string message, TimeSpan? retryAfter = null) =>
        new(code, message, ErrorType.Unavailable, RetryAfterDetails(retryAfter));

    /// <summary>Name of the detail with the number of seconds after which a retry can succeed.</summary>
    public const string RetryAfterDetail = "retryAfter";

    private static Dictionary<string, object?>? RetryAfterDetails(TimeSpan? retryAfter) =>
        retryAfter is { } delay
            ? new Dictionary<string, object?> { [RetryAfterDetail] = (int)Math.Ceiling(Math.Max(0, delay.TotalSeconds)) }
            : null;
}
