using Jmac.SharedKernel.Domain;

namespace Jmac.Modules.Sync.Domain;

/// <summary>A stored response for an <c>Idempotency-Key</c>; kept for 48 hours.</summary>
public sealed class IdempotencyRecord : UserOwnedEntity
{
    public static readonly TimeSpan Retention = TimeSpan.FromHours(48);

    private IdempotencyRecord()
    {
    }

    public IdempotencyRecord(Guid id, Guid userId, string key, string requestHash, int statusCode, string? body, string? location, string? etag)
        : base(id, userId)
    {
        Key = key;
        RequestHash = requestHash;
        StatusCode = statusCode;
        Body = body;
        Location = location;
        ETag = etag;
    }

    public string Key { get; private set; } = string.Empty;

    public string RequestHash { get; private set; } = string.Empty;

    public int StatusCode { get; private set; }

    public string? Body { get; private set; }

    public string? Location { get; private set; }

    public string? ETag { get; private set; }
}
