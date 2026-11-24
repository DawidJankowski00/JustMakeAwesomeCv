using Jmac.Infrastructure.Persistence;
using Jmac.Modules.Identity.Domain;
using Jmac.Modules.Identity.Persistence;
using Jmac.SharedKernel;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;

namespace Jmac.Modules.Identity.Features;

/// <summary>Maps an external identity (token subject) to the internal user, creating the user on first sign-in.</summary>
public sealed class UserProvisioning(
    IdentityDbContext db,
    IIdGenerator ids,
    TimeProvider time,
    IMemoryCache cache)
{
    private static readonly TimeSpan CacheDuration = TimeSpan.FromMinutes(10);
    private static readonly TimeSpan LastSeenResolution = TimeSpan.FromHours(1);

    public async Task<Guid> EnsureUserAsync(string subject, string? email, string? displayName, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(subject);

        var cacheKey = $"identity:user:{subject}";
        if (cache.TryGetValue(cacheKey, out Guid cachedId))
        {
            return cachedId;
        }

        var now = time.GetUtcNow();
        var existing = await db.Users
            .Where(u => u.ExternalSubjectId == subject)
            .Select(u => new { u.Id, u.LastSeenAt })
            .FirstOrDefaultAsync(cancellationToken);

        Guid userId;
        if (existing is not null)
        {
            userId = existing.Id;
            if (now - existing.LastSeenAt > LastSeenResolution)
            {
                await db.Users.Where(u => u.Id == userId)
                    .ExecuteUpdateWithNewVersionAsync(db, set => set.SetProperty(u => u.LastSeenAt, now), cancellationToken);
            }
        }
        else
        {
            userId = await CreateAsync(subject, email, displayName, now, cancellationToken);
        }

        cache.Set(cacheKey, userId, CacheDuration);
        return userId;
    }

    private async Task<Guid> CreateAsync(string subject, string? email, string? displayName, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var user = new User(ids.NewId(), subject, email, displayName, now);
        db.Users.Add(user);
        try
        {
            await db.SaveChangesAsync(cancellationToken);
            return user.Id;
        }
        catch (DbUpdateException exception) when (Jmac.Infrastructure.Persistence.DbErrors.IsUniqueViolation(exception.InnerException))
        {
            // A concurrent first request created the same user.
            db.Entry(user).State = EntityState.Detached;
            return await db.Users.Where(u => u.ExternalSubjectId == subject).Select(u => u.Id).FirstAsync(cancellationToken);
        }
    }
}
