using System.Globalization;
using System.Net.Http.Headers;
using Jmac.Endpoints;
using Jmac.Infrastructure.Files;
using Jmac.SharedKernel.Files;
using Microsoft.AspNetCore.Http.HttpResults;

namespace Jmac.Api.Storage;

/// <summary>
/// Signed <c>PUT</c> and <c>GET /api/v1/storage/{key}</c> endpoints for <see cref="LocalFileStorage"/>.
/// Endpoints are anonymous and authorized solely by the short-lived HMAC-SHA256 query signature, matching
/// the SAS URL contract used by web and desktop clients.
/// </summary>
internal static class LocalStorageEndpoints
{
    public static void MapLocalStorageEndpoints(this RouteGroupBuilder api)
    {
        var storage = api.MapGroup("/storage").WithTags("Local storage").AllowAnonymous();

        storage.MapPut("/{**key}", UploadAsync)
            .WithName("UploadLocalStorageObject")
            .ExcludeFromDescription();

        storage.MapGet("/{**key}", DownloadAsync)
            .WithName("DownloadLocalStorageObject")
            .ExcludeFromDescription();
    }

    private static async Task<IResult> UploadAsync(
        string key,
        HttpRequest request,
        LocalStorageSigner signer,
        LocalFileStorage storage,
        CancellationToken cancellationToken)
    {
        if (!LocalFileStorage.TryValidateKey(key, out _)
            || !TryReadExpiry(request, out var exp)
            || !TryReadQuery(request, "ct", out var signedContentType)
            || !TryReadQuery(request, "sig", out var sig))
        {
            return Forbidden();
        }

        var actualContentType = ExtractMediaType(request.ContentType);
        if (!string.Equals(actualContentType, signedContentType, StringComparison.OrdinalIgnoreCase)
            || !signer.VerifyUpload(key, signedContentType, exp, sig))
        {
            return Forbidden();
        }

        if (request.ContentLength is > FileRules.MaxSizeBytes)
        {
            return PayloadTooLarge();
        }

        LocalUploadOutcome outcome;
        try
        {
            outcome = await storage.WriteStreamAsync(key, request.Body, FileRules.MaxSizeBytes, cancellationToken);
        }
        catch (ArgumentException)
        {
            return Forbidden();
        }

        return outcome == LocalUploadOutcome.TooLarge
            ? PayloadTooLarge()
            : TypedResults.StatusCode(StatusCodes.Status201Created);
    }

    private static async Task<IResult> DownloadAsync(
        string key,
        HttpRequest request,
        HttpResponse response,
        LocalStorageSigner signer,
        LocalFileStorage storage,
        CancellationToken cancellationToken)
    {
        if (!LocalFileStorage.TryValidateKey(key, out _)
            || !TryReadExpiry(request, out var exp)
            || !TryReadQuery(request, "fn", out var fileName)
            || !TryReadQuery(request, "sig", out var sig)
            || !signer.VerifyDownload(key, fileName, exp, sig))
        {
            return Forbidden();
        }

        FileStream? stream;
        try
        {
            stream = await storage.OpenReadAsync(key, cancellationToken);
        }
        catch (ArgumentException)
        {
            return Forbidden();
        }

        if (stream is null)
        {
            return TypedResults.NotFound();
        }

        response.Headers.ContentDisposition = $"attachment; filename*=UTF-8''{Uri.EscapeDataString(fileName)}";
        var contentType = FileRules.ContentTypeFor(fileName) ?? "application/octet-stream";
        return Results.File(stream, contentType);
    }

    private static bool TryReadExpiry(HttpRequest request, out long expiresUnix)
    {
        expiresUnix = 0;
        return request.Query.TryGetValue("exp", out var raw)
            && raw.Count == 1
            && long.TryParse(raw[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out expiresUnix);
    }

    private static bool TryReadQuery(HttpRequest request, string name, out string value)
    {
        value = string.Empty;
        if (!request.Query.TryGetValue(name, out var raw) || raw.Count != 1 || string.IsNullOrWhiteSpace(raw[0]))
        {
            return false;
        }

        value = raw[0]!;
        return true;
    }

    private static string? ExtractMediaType(string? contentType) =>
        MediaTypeHeaderValue.TryParse(contentType, out var parsed) ? parsed.MediaType : contentType;

    private static ProblemHttpResult Forbidden() =>
        TypedResults.Problem(
            detail: "The storage signature is missing, invalid or expired.",
            statusCode: StatusCodes.Status403Forbidden,
            extensions: new Dictionary<string, object?> { [ErrorResults.CodeExtension] = "storage_signature_invalid" });

    private static ProblemHttpResult PayloadTooLarge() =>
        TypedResults.Problem(
            detail: $"Files cannot exceed {FileRules.MaxSizeBytes} bytes.",
            statusCode: StatusCodes.Status413PayloadTooLarge,
            extensions: new Dictionary<string, object?> { [ErrorResults.CodeExtension] = "file_too_large" });
}
