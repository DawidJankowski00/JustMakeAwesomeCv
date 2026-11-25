using Jmac.SharedKernel.Domain;

namespace Jmac.Modules.Identity.Domain;

/// <summary>Kind of client authenticated against the local API with a revocable token.</summary>
public enum LocalClientKind
{
    Browser = 0,
    Extension = 1,
}

/// <summary>
/// A browser session or paired browser extension issued a revocable token by the local API.
/// </summary>
public sealed class LocalClient : Entity
{
    public const int MaxNameLength = 200;
    public const int MaxOriginLength = 256;

    private LocalClient()
    {
    }

    public LocalClient(Guid id, LocalClientKind kind, string? name, string? origin, DateTimeOffset now)
        : base(id)
    {
        Kind = kind;
        Name = NormalizeOptional(name, MaxNameLength);
        Origin = NormalizeOptional(origin, MaxOriginLength);
        LastSeenAt = now;
    }

    public LocalClientKind Kind { get; private set; }

    public string? Name { get; private set; }

    public string? Origin { get; private set; }

    public DateTimeOffset LastSeenAt { get; private set; }

    public DateTimeOffset? RevokedAt { get; private set; }

    public bool IsRevoked => RevokedAt is not null;

    public void Touch(DateTimeOffset now)
    {
        if (now > LastSeenAt)
        {
            LastSeenAt = now;
        }
    }

    public bool Revoke(DateTimeOffset now)
    {
        if (RevokedAt is not null)
        {
            return false;
        }

        RevokedAt = now;
        return true;
    }

    private static string? NormalizeOptional(string? value, int maxLength)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        var trimmed = value.Trim();
        return trimmed.Length > maxLength ? trimmed[..maxLength] : trimmed;
    }
}
