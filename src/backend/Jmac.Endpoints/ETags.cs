using System.Globalization;
using Microsoft.AspNetCore.Http;
using Microsoft.Net.Http.Headers;

namespace Jmac.Endpoints;

/// <summary>Strong ETags built from SQL <c>rowversion</c> values.</summary>
public static class ETags
{
    public static string From(ulong rowVersion) => $"\"{rowVersion.ToString("x16", CultureInfo.InvariantCulture)}\"";

    /// <summary>Writes the ETag response header.</summary>
    public static void SetETag(this HttpResponse response, ulong rowVersion)
    {
        ArgumentNullException.ThrowIfNull(response);
        response.Headers.ETag = From(rowVersion);
    }

    /// <summary>
    /// Reads a single strong ETag from <c>If-Match</c>. Returns <see langword="null"/> when the header is
    /// absent or <c>*</c> (unconditional update).
    /// </summary>
    public static ulong? GetIfMatchRowVersion(this HttpRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        var header = request.Headers.IfMatch.ToString();
        if (string.IsNullOrWhiteSpace(header) || header.Trim() == "*")
        {
            return null;
        }

        if (EntityTagHeaderValue.TryParse(header, out var tag) && !tag.IsWeak
            && ulong.TryParse(tag.Tag.Value?.Trim('"'), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var value))
        {
            return value;
        }

        // An unparsable tag can never match the current version.
        return 0;
    }

    /// <summary>Whether <c>If-None-Match</c> names this version: the client already has it (304).</summary>
    public static bool HasIfNoneMatch(this HttpRequest request, ulong rowVersion)
    {
        ArgumentNullException.ThrowIfNull(request);
        var current = From(rowVersion);
        return EntityTagHeaderValue.TryParseList(request.Headers.IfNoneMatch, out var tags) && tags.Any(tag => tag.Tag.Equals(current, StringComparison.Ordinal));
    }
}
