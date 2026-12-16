using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Jmac.SharedKernel.Contracts;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Json;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace Jmac.Endpoints;

/// <summary>
/// Makes write endpoints safe to retry: when the request carries an <c>Idempotency-Key</c> header, the first
/// response is stored and returned again for retries with the same key and payload (offline queues of the
/// desktop app and the extension). The same key with a different payload is rejected with 422.
/// </summary>
public sealed class IdempotencyFilter : IEndpointFilter
{
    public const string HeaderName = "Idempotency-Key";

    public async ValueTask<object?> InvokeAsync(EndpointFilterInvocationContext context, EndpointFilterDelegate next)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(next);

        var http = context.HttpContext;
        var key = http.Request.Headers[HeaderName].ToString();
        var store = http.RequestServices.GetService<IIdempotencyStore>();
        if (string.IsNullOrEmpty(key) || store is null)
        {
            return await next(context);
        }

        if (key.Length > 100)
        {
            return TypedResults.Problem(
                detail: "Idempotency-Key must be at most 100 characters.",
                statusCode: StatusCodes.Status400BadRequest,
                extensions: new Dictionary<string, object?> { [ErrorResults.CodeExtension] = "idempotency_key_invalid" });
        }

        var json = http.RequestServices.GetRequiredService<IOptions<JsonOptions>>().Value.SerializerOptions;
        var requestHash = Hash(http.Request, context.Arguments, json);

        if (await store.TryReserveAsync(key, requestHash, http.RequestAborted) is { } stored)
        {
            return Replay(http, stored, requestHash);
        }

        object? result;
        try
        {
            result = await next(context);
        }
        catch
        {
            await store.ReleaseAsync(key, CancellationToken.None);
            throw;
        }

        // Only completed outcomes are stored; server errors may succeed on a later retry, and so may a request
        // refused because the resource changed meanwhile (412: nothing was done, and keeping the answer would refuse
        // every retry of the key) or because a limit was reached (429: it passes). The response is saved even if
        // the client disconnected meanwhile, because the operation itself has completed.
        if (result is IStatusCodeHttpResult { StatusCode: { } status } && status < 500 && status is not (StatusCodes.Status412PreconditionFailed or StatusCodes.Status429TooManyRequests))
        {
            var body = result is IValueHttpResult { Value: { } value } ? JsonSerializer.Serialize(value, value.GetType(), json) : null;
            var etag = http.Response.Headers.ETag.ToString();
            await store.CompleteAsync(
                key,
                new StoredResponse(requestHash, status, body, GetLocation(result), etag.Length > 0 ? etag : null),
                CancellationToken.None);
        }
        else
        {
            await store.ReleaseAsync(key, CancellationToken.None);
        }

        return result;
    }

    private static IResult Replay(HttpContext http, StoredResponse stored, string requestHash)
    {
        if (stored.RequestHash != requestHash)
        {
            return TypedResults.Problem(
                detail: "This Idempotency-Key was already used for a different request.",
                statusCode: StatusCodes.Status422UnprocessableEntity,
                extensions: new Dictionary<string, object?> { [ErrorResults.CodeExtension] = "idempotency_key_reused" });
        }

        if (stored.InProgress)
        {
            http.Response.Headers.RetryAfter = "1";
            return TypedResults.Problem(
                detail: "A request with this Idempotency-Key is still being processed. Retry shortly.",
                statusCode: StatusCodes.Status409Conflict,
                extensions: new Dictionary<string, object?> { [ErrorResults.CodeExtension] = "idempotency_request_in_progress" });
        }

        http.Response.Headers["Idempotent-Replayed"] = "true";
        if (stored.Location is not null)
        {
            http.Response.Headers.Location = stored.Location;
        }

        if (stored.ETag is not null)
        {
            http.Response.Headers.ETag = stored.ETag;
        }

        if (stored.Body is null)
        {
            return Results.StatusCode(stored.StatusCode);
        }

        var contentType = stored.StatusCode >= 400 ? "application/problem+json" : "application/json";
        return Results.Text(stored.Body, contentType, Encoding.UTF8, stored.StatusCode);
    }

    private static string? GetLocation(object? result) =>
        result?.GetType().GetProperty("Location")?.GetValue(result) as string;

    private static string Hash(HttpRequest request, IList<object?> arguments, JsonSerializerOptions json)
    {
        var builder = new StringBuilder()
            .Append(request.Method).Append(' ').Append(request.Path).Append(request.QueryString).Append('\n')
            .Append(request.Headers.IfMatch.ToString()).Append('\n');

        // Request DTOs (by convention named *Request) identify the payload; injected services are skipped.
        foreach (var argument in arguments.OfType<object>().Where(a => a.GetType().Name.EndsWith("Request", StringComparison.Ordinal)))
        {
            builder.Append(JsonSerializer.Serialize(argument, argument.GetType(), json)).Append('\n');
        }

        return Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(builder.ToString())));
    }
}

public static class IdempotencyFilterExtensions
{
    /// <summary>Supports the <c>Idempotency-Key</c> header on this endpoint.</summary>
    public static RouteHandlerBuilder Idempotent(this RouteHandlerBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        return builder
            .AddEndpointFilter<IdempotencyFilter>()
            .ProducesProblem(StatusCodes.Status422UnprocessableEntity);
    }
}

