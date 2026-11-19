using Jmac.Modules.Sync.Domain;
using Jmac.Modules.Sync.Persistence;
using Jmac.SharedKernel;
using Jmac.SharedKernel.Contracts;
using Jmac.SharedKernel.Users;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace Jmac.Modules.Sync.Features;

/// <summary>Stores idempotent responses per user; expired keys of the user are removed on each write.</summary>
internal sealed class IdempotencyStore(SyncDbContext db, ICurrentUser currentUser, IIdGenerator ids, TimeProvider time) : IIdempotencyStore
{
    public async Task<StoredResponse?> GetAsync(string key, CancellationToken cancellationToken)
    {
        var since = time.GetUtcNow() - IdempotencyRecord.Retention;
        var record = await db.IdempotencyKeys.AsNoTracking()
            .FirstOrDefaultAsync(r => r.Key == key && r.CreatedAt >= since, cancellationToken);
        return record is null ? null : new StoredResponse(record.RequestHash, record.StatusCode, record.Body, record.Location, record.ETag);
    }

    public async Task SaveAsync(string key, StoredResponse response, CancellationToken cancellationToken)
    {
        if (currentUser.UserId is not { } userId)
        {
            return;
        }

        var expired = time.GetUtcNow() - IdempotencyRecord.Retention;
        await db.IdempotencyKeys.Where(r => r.CreatedAt < expired || r.Key == key).ExecuteDeleteAsync(cancellationToken);

        db.IdempotencyKeys.Add(new IdempotencyRecord(
            ids.NewId(), userId, key, response.RequestHash, response.StatusCode, response.Body, response.Location, response.ETag));
        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException exception) when (exception.InnerException is SqlException { Number: 2601 or 2627 })
        {
            // A concurrent retry stored the same key first; its response is equivalent.
        }
    }
}
