using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.Extensions.Options;

namespace Jmac.Api.Local;

/// <summary>The browser extension the desktop app installed in the data folder; null: none, or its files cannot be read.</summary>
public sealed record LocalExtensionResponse(string? Version);

/// <summary>
/// Tells a paired extension which version waits in the data folder: an open browser keeps running the old one until the
/// extension reloads itself. Only the version is said, never a path.
/// </summary>
internal static partial class LocalExtensionEndpoints
{
    /// <summary>A manifest is about 2 KB; a larger file is not one of ours.</summary>
    private const int MaxManifestBytes = 256 * 1024;

    public static void MapLocalExtensionEndpoints(this RouteGroupBuilder local) =>
        local.MapGet("/extension", GetAsync)
            .RequireAuthorization()
            .WithName("GetLocalExtension")
            .WithSummary("The version of the browser extension installed in the data folder.");

    private static async Task<Ok<LocalExtensionResponse>> GetAsync(IOptions<LocalOptions> options, CancellationToken cancellationToken) =>
        TypedResults.Ok(new LocalExtensionResponse(
            await ReadVersionAsync(Path.Combine(options.Value.ResolveDataDirectory(), "extension", "manifest.json"), cancellationToken)));

    private static async Task<string?> ReadVersionAsync(string manifest, CancellationToken cancellationToken)
    {
        try
        {
            // The desktop app may be replacing the file right now: never in its way.
            await using var file = new FileStream(manifest, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            if (file.Length > MaxManifestBytes)
            {
                return null;
            }

            using var document = await JsonDocument.ParseAsync(file, cancellationToken: cancellationToken);
            return document.RootElement is { ValueKind: JsonValueKind.Object } root
                && root.TryGetProperty("version", out var version)
                && version.ValueKind == JsonValueKind.String
                && version.GetString() is { } text
                && ExtensionVersion().IsMatch(text)
                    ? text
                    : null;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or JsonException)
        {
            return null;
        }
    }

    /// <summary>One to four numbers, as Chrome accepts them.</summary>
    [GeneratedRegex(@"^\d{1,5}(\.\d{1,5}){0,3}\z", RegexOptions.CultureInvariant)]
    private static partial Regex ExtensionVersion();
}
