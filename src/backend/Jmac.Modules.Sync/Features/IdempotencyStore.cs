using Jmac.Infrastructure.Persistence;
using Jmac.Modules.Sync.Domain;
using Jmac.Modules.Sync.Persistence;
using Jmac.SharedKernel;
using Jmac.SharedKernel.Contracts;
using Jmac.SharedKernel.Users;
using Microsoft.EntityFrameworkCore;

namespace Jmac.Modules.Sync.Features;

/// <summary>
/// Stores idempotent responses per user. A key is reserved (unique index on user + key) before the request
/// runs, so concurrent retries cannot execute the same operation twice. Expired keys of the user are removed
/// when a new key is reserved; reservations of requests that crashed expire after a short time.
/// </summary>
internal sealed class IdempotencyStore(SyncDbContext db, ICurrentUser currentUser, IIdGenerator ids, TimeProvider time) : IIdempotencyStore
{
    public static readonly TimeSpan AbandonedReservation = TimeSpan.FromMinutes(2);

    public async Task<StoredResponse?> TryReserveAsync(string key, string requestHash, CancellationToken cancellationToken)
    {
        var userId = currentUser.RequiredUserId;
        var now = time.GetUtcNow();
        var expired = now - IdempotencyRecord.Retention;
        var abandoned = now - AbandonedReservation;

        // Expired keys and reservations left behind by crashed requests no longer block the key.
        await db.IdempotencyKeys
            .Where(r => r.CreatedAt < expired || (r.Key == key && r.StatusCode == 0 && r.CreatedAt < abandoned))
            .ExecuteDeleteAsync(cancellationToken);

        db.IdempotencyKeys.Add(new IdempotencyRecord(ids.NewId(), userId, key, requestHash, statusCode: 0, body: null, location: null, etag: null));
        try
        {
            await db.SaveChangesAsync(cancellationToken);
            return null;
        }
        catch (DbUpdateException exception) when (Jmac.Infrastructure.Persistence.DbErrors.IsUniqueViolation(exception.InnerException))
        {
            db.ChangeTracker.Clear();
            var existing = await db.IdempotencyKeys.AsNoTracking().FirstAsync(r => r.Key == key, cancellationToken);
            return new StoredResponse(existing.RequestHash, existing.StatusCode, existing.Body, existing.Location, existing.ETag);
        }
    }

    public async Task CompleteAsync(string key, StoredResponse response, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(response);
        await db.IdempotencyKeys
            .Where(r => r.Key == key && r.StatusCode == 0)
            .ExecuteUpdateWithNewVersionAsync(
                db,
                set => set
                    .SetProperty(r => r.StatusCode, response.StatusCode)
                    .SetProperty(r => r.Body, response.Body)
                    .SetProperty(r => r.Location, response.Location)
                    .SetProperty(r => r.ETag, response.ETag),
                cancellationToken);
    }

    public async Task ReleaseAsync(string key, CancellationToken cancellationToken) =>
        await db.IdempotencyKeys.Where(r => r.Key == key && r.StatusCode == 0).ExecuteDeleteAsync(cancellationToken);
}
