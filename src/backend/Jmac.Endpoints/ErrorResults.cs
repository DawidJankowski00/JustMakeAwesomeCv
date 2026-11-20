using Jmac.SharedKernel.Results;
using Microsoft.AspNetCore.Http;

namespace Jmac.Endpoints;

/// <summary>Maps expected failures to RFC 9457 Problem Details with a stable <c>code</c> extension.</summary>
public static class ErrorResults
{
    public const string CodeExtension = "code";

    public static IResult ToProblem(this Error error)
    {
        ArgumentNullException.ThrowIfNull(error);

        var status = error.Type switch
        {
            ErrorType.Validation => StatusCodes.Status400BadRequest,
            ErrorType.NotFound => StatusCodes.Status404NotFound,
            ErrorType.Conflict => StatusCodes.Status409Conflict,
            ErrorType.PreconditionFailed => StatusCodes.Status412PreconditionFailed,
            ErrorType.Forbidden => StatusCodes.Status403Forbidden,
            ErrorType.Unprocessable => StatusCodes.Status422UnprocessableEntity,
            ErrorType.TooManyRequests => StatusCodes.Status429TooManyRequests,
            ErrorType.Unavailable => StatusCodes.Status503ServiceUnavailable,
            _ => StatusCodes.Status500InternalServerError,
        };

        var extensions = new Dictionary<string, object?> { [CodeExtension] = error.Code };
        if (error.Details is not null)
        {
            foreach (var (key, value) in error.Details)
            {
                extensions[key] = value;
            }
        }

        var problem = TypedResults.Problem(detail: error.Message, statusCode: status, extensions: extensions);
        return extensions.TryGetValue(Error.RetryAfterDetail, out var seconds) && seconds is int retryAfter
            ? new WithRetryAfter(problem, retryAfter)
            : problem;
    }

    /// <summary>Adds the <c>Retry-After</c> header (seconds) next to the <c>retryAfter</c> detail.</summary>
    private sealed class WithRetryAfter(IResult inner, int seconds) : IResult, IStatusCodeHttpResult
    {
        public int? StatusCode => (inner as IStatusCodeHttpResult)?.StatusCode;

        public Task ExecuteAsync(HttpContext httpContext)
        {
            ArgumentNullException.ThrowIfNull(httpContext);
            httpContext.Response.Headers.RetryAfter = seconds.ToString(System.Globalization.CultureInfo.InvariantCulture);
            return inner.ExecuteAsync(httpContext);
        }
    }

    /// <summary>Returns <paramref name="onSuccess"/> for a successful result, Problem Details otherwise.</summary>
    public static IResult Match<T>(this Result<T> result, Func<T, IResult> onSuccess)
    {
        ArgumentNullException.ThrowIfNull(onSuccess);
        return result.IsSuccess ? onSuccess(result.Value) : result.Error.ToProblem();
    }
}
