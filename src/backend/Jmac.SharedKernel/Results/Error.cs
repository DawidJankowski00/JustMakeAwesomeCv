namespace Jmac.SharedKernel.Results;

/// <summary>Kind of failure; mapped to an HTTP status code at the API boundary.</summary>
public enum ErrorType
{
    Validation,
    NotFound,
    Conflict,
    PreconditionFailed,
    Forbidden,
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
}
