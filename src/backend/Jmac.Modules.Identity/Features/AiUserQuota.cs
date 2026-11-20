using Jmac.Modules.Identity.Domain;
using Jmac.Modules.Identity.Persistence;
using Jmac.SharedKernel.Contracts;
using Jmac.SharedKernel.Users;
using Microsoft.EntityFrameworkCore;

namespace Jmac.Modules.Identity.Features;

/// <summary>Exposes the user's daily AI request quota to the AI module.</summary>
internal sealed class AiUserQuota(IdentityDbContext db, ICurrentUser currentUser) : IAiUserQuota
{
    public async Task<int> GetDailyRequestQuotaAsync(CancellationToken cancellationToken)
    {
        var userId = currentUser.RequiredUserId;
        var quota = await db.Users.AsNoTracking()
            .Where(u => u.Id == userId)
            .Select(u => (int?)u.AiDailyRequestQuota)
            .FirstOrDefaultAsync(cancellationToken);
        return quota ?? User.DefaultAiDailyRequestQuota;
    }
}
