using Jmac.Modules.Identity.Domain;
using Jmac.Modules.Identity.Persistence;
using Jmac.SharedKernel.Contracts;
using Microsoft.EntityFrameworkCore;

namespace Jmac.Modules.Identity.Features;

/// <summary>Exposes the user's folder template to other modules.</summary>
internal sealed class FolderTemplateProvider(IdentityDbContext db) : IFolderTemplateProvider
{
    public async Task<IReadOnlyList<string>> GetFolderTemplateAsync(CancellationToken cancellationToken)
    {
        var settings = await db.UserSettings.AsNoTracking().FirstOrDefaultAsync(cancellationToken);
        return settings?.FolderTemplate ?? UserSettings.DefaultFolderTemplate;
    }
}
