namespace Jmac.SharedKernel.Contracts;

/// <summary>One changed row for offline clients; <see cref="Deleted"/> rows are tombstones.</summary>
public sealed record SyncChange(string Entity, Guid Id, ulong RowVersion, bool Deleted, object? Data);

/// <summary>
/// Public contract implemented by modules whose data offline clients synchronize. Returns the user's
/// rows with <c>since &lt; RowVersion &lt;= upTo</c> (including soft-deleted ones), ordered by RowVersion.
/// </summary>
public interface ISyncSource
{
    Task<IReadOnlyList<SyncChange>> GetChangesAsync(Guid userId, ulong since, ulong upTo, int limit, CancellationToken cancellationToken);
}

/// <summary>
/// A response stored for an idempotency key, replayed when the same request is retried.
/// <see cref="StatusCode"/> 0 means the first request is still being processed.
/// </summary>
public sealed record StoredResponse(string RequestHash, int StatusCode, string? Body, string? Location, string? ETag)
{
    public bool InProgress => StatusCode == 0;
}

/// <summary>Storage for <c>Idempotency-Key</c> responses (implemented by the sync module).</summary>
public interface IIdempotencyStore
{
    /// <summary>
    /// Reserves the key for this request. Returns null when the caller now owns the key and must call
    /// <see cref="CompleteAsync"/> or <see cref="ReleaseAsync"/>; otherwise returns the existing entry
    /// (in progress, completed, or created for a different request hash).
    /// </summary>
    Task<StoredResponse?> TryReserveAsync(string key, string requestHash, CancellationToken cancellationToken);

    Task CompleteAsync(string key, StoredResponse response, CancellationToken cancellationToken);

    /// <summary>Removes a reservation whose request failed, so a retry can run again.</summary>
    Task ReleaseAsync(string key, CancellationToken cancellationToken);
}
