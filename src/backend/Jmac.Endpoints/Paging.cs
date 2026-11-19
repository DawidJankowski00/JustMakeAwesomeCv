using System.Buffers.Text;
using System.Globalization;
using System.Text;

namespace Jmac.Endpoints;

/// <summary>A page of results with an opaque cursor for the next page.</summary>
public sealed record Page<T>(IReadOnlyList<T> Items, string? NextCursor);

/// <summary>Opaque, URL-safe page cursors. Clients must treat the value as a token.</summary>
public static class PageCursor
{
    public const int DefaultLimit = 50;
    public const int MaxLimit = 200;

    public static string Encode(int offset) =>
        Base64Url.EncodeToString(Encoding.UTF8.GetBytes($"o:{offset.ToString(CultureInfo.InvariantCulture)}"));

    /// <summary>Decodes a cursor; invalid or missing cursors start from the beginning.</summary>
    public static int DecodeOffset(string? cursor)
    {
        if (string.IsNullOrEmpty(cursor))
        {
            return 0;
        }

        try
        {
            var text = Encoding.UTF8.GetString(Base64Url.DecodeFromChars(cursor));
            return text.StartsWith("o:", StringComparison.Ordinal)
                && int.TryParse(text.AsSpan(2), NumberStyles.None, CultureInfo.InvariantCulture, out var offset)
                ? offset
                : 0;
        }
        catch (FormatException)
        {
            return 0;
        }
    }

    public static int ClampLimit(int? limit) => Math.Clamp(limit ?? DefaultLimit, 1, MaxLimit);

    /// <summary>Builds a page from <paramref name="limit"/> + 1 fetched rows.</summary>
    public static Page<T> ToPage<T>(IReadOnlyList<T> fetched, int offset, int limit)
    {
        ArgumentNullException.ThrowIfNull(fetched);
        var hasMore = fetched.Count > limit;
        var items = hasMore ? fetched.Take(limit).ToList() : fetched;
        return new Page<T>(items, hasMore ? Encode(offset + limit) : null);
    }
}
