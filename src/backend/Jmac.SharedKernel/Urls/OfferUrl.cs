using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace Jmac.SharedKernel.Urls;

/// <summary>Job portal an offer comes from.</summary>
public enum OfferSource
{
    Other = 0,
    Manual = 1,
    JustJoinIt = 2,
    TheProtocol = 3,
    Olx = 4,
    PracaPl = 5,
    LinkedIn = 6,
}

/// <summary>
/// A job offer URL in canonical form, used for duplicate detection. The same rules are implemented in
/// TypeScript for the browser extension and both are tested with <c>tests/fixtures/url-normalization.json</c>.
/// </summary>
public sealed partial record OfferUrl(string Normalized, OfferSource Source, string? ExternalId)
{
    private static readonly HashSet<string> TrackingParameters = new(StringComparer.OrdinalIgnoreCase)
    {
        "fbclid", "gclid", "dclid", "msclkid", "ref", "refid", "trk", "trackingid", "src", "source",
        "mc_cid", "mc_eid", "_ga", "igshid", "si",
    };

    /// <summary>SHA-256 of <see cref="Normalized"/>, stored in a unique index.</summary>
    public byte[] Hash => SHA256.HashData(Encoding.UTF8.GetBytes(Normalized));

    /// <summary>Parses and normalizes an absolute http(s) URL.</summary>
    public static bool TryParse(string? value, out OfferUrl? url)
    {
        url = null;
        if (string.IsNullOrWhiteSpace(value)
            || !Uri.TryCreate(value.Trim(), UriKind.Absolute, out var uri)
            || (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
        {
            return false;
        }

        var host = uri.IdnHost.ToLowerInvariant();
        if (host.StartsWith("www.", StringComparison.Ordinal))
        {
            host = host[4..];
        }

        var path = uri.AbsolutePath.TrimEnd('/');
        var query = ParseQuery(uri.Query);

        var (source, externalId) = Identify(host, path, query);

        if (source == OfferSource.LinkedIn && externalId is not null)
        {
            url = new OfferUrl($"https://linkedin.com/jobs/view/{externalId}", source, externalId);
            return true;
        }

        var kept = query
            .Where(pair => !IsTracking(pair.Key))
            .OrderBy(pair => pair.Key, StringComparer.Ordinal)
            .ThenBy(pair => pair.Value, StringComparer.Ordinal)
            .Select(pair => pair.Value.Length == 0 ? pair.Key : $"{pair.Key}={pair.Value}")
            .ToList();

        var normalized = new StringBuilder("https://").Append(host).Append(path);
        if (kept.Count > 0)
        {
            normalized.Append('?').AppendJoin('&', kept);
        }

        url = new OfferUrl(normalized.ToString(), source, externalId);
        return true;
    }

    private static bool IsTracking(string key) =>
        key.StartsWith("utm_", StringComparison.OrdinalIgnoreCase) || TrackingParameters.Contains(key);

    private static List<KeyValuePair<string, string>> ParseQuery(string query)
    {
        var result = new List<KeyValuePair<string, string>>();
        foreach (var part in query.TrimStart('?').Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            var separator = part.IndexOf('=', StringComparison.Ordinal);
            var key = Uri.UnescapeDataString(separator < 0 ? part : part[..separator]).ToLowerInvariant();
            var value = separator < 0 ? string.Empty : part[(separator + 1)..];
            result.Add(new KeyValuePair<string, string>(key, value));
        }

        return result;
    }

    private static (OfferSource Source, string? ExternalId) Identify(
        string host, string path, List<KeyValuePair<string, string>> query)
    {
        if (host is "justjoin.it" || host.EndsWith(".justjoin.it", StringComparison.Ordinal))
        {
            var match = JustJoinItPath().Match(path);
            return (OfferSource.JustJoinIt, match.Success ? match.Groups["id"].Value.ToLowerInvariant() : null);
        }

        if (host is "theprotocol.it" || host.EndsWith(".theprotocol.it", StringComparison.Ordinal))
        {
            var match = TheProtocolPath().Match(path);
            return (OfferSource.TheProtocol, match.Success ? match.Groups["id"].Value.ToLowerInvariant() : null);
        }

        if (host is "olx.pl" || host.EndsWith(".olx.pl", StringComparison.Ordinal))
        {
            var match = OlxPath().Match(path);
            return (OfferSource.Olx, match.Success ? match.Groups["id"].Value.ToUpperInvariant() : null);
        }

        if (host is "praca.pl" || host.EndsWith(".praca.pl", StringComparison.Ordinal))
        {
            var match = PracaPlPath().Match(path);
            return (OfferSource.PracaPl, match.Success ? match.Groups["id"].Value : null);
        }

        if (host is "linkedin.com" || host.EndsWith(".linkedin.com", StringComparison.Ordinal))
        {
            var match = LinkedInPath().Match(path);
            if (match.Success)
            {
                return (OfferSource.LinkedIn, match.Groups["id"].Value);
            }

            var current = query.FirstOrDefault(pair => pair.Key == "currentjobid").Value;
            return (OfferSource.LinkedIn, current is not null && LinkedInId().IsMatch(current) ? current : null);
        }

        return (OfferSource.Other, null);
    }

    [GeneratedRegex(@"^/job-offer/(?<id>[^/]+)$", RegexOptions.IgnoreCase)]
    private static partial Regex JustJoinItPath();

    [GeneratedRegex(@",oferta,(?<id>[a-z0-9-]+)$", RegexOptions.IgnoreCase)]
    private static partial Regex TheProtocolPath();

    [GeneratedRegex(@"-ID(?<id>[a-z0-9]+)\.html$", RegexOptions.IgnoreCase)]
    private static partial Regex OlxPath();

    [GeneratedRegex(@"_(?<id>\d+)\.html$", RegexOptions.IgnoreCase)]
    private static partial Regex PracaPlPath();

    [GeneratedRegex(@"^/jobs/view/(?:[^/]*-)?(?<id>\d{6,})$", RegexOptions.IgnoreCase)]
    private static partial Regex LinkedInPath();

    [GeneratedRegex(@"^\d{6,}$")]
    private static partial Regex LinkedInId();
}
