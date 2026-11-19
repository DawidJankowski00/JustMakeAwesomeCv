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

/// <summary>A response stored for an idempotency key, replayed when the same request is retried.</summary>
public sealed record StoredResponse(string RequestHash, int StatusCode, string? Body, string? Location, string? ETag);

/// <summary>Storage for <c>Idempotency-Key</c> responses (implemented by the sync module).</summary>
public interface IIdempotencyStore
{
    Task<StoredResponse?> GetAsync(string key, CancellationToken cancellationToken);

    Task SaveAsync(string key, StoredResponse response, CancellationToken cancellationToken);
}
