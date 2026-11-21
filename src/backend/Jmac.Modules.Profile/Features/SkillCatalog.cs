using Jmac.Modules.Profile.Domain;
using Jmac.Modules.Profile.Persistence;
using Jmac.SharedKernel.Contracts;
using Jmac.SharedKernel.Users;
using Microsoft.EntityFrameworkCore;

namespace Jmac.Modules.Profile.Features;

/// <summary>Matches names against the catalogue for other modules (read only: nothing is added).</summary>
internal sealed class SkillCatalog(ProfileDbContext db, ICurrentUser currentUser) : ISkillCatalog
{
    public async Task<IReadOnlyDictionary<string, CatalogSkillMatch>> MatchAsync(
        IReadOnlyCollection<string> names, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(names);
        var userId = currentUser.UserId;
        var byKey = names
            .Where(name => !string.IsNullOrWhiteSpace(name))
            .GroupBy(Skill.ToAliasKey, StringComparer.Ordinal)
            .ToDictionary(group => group.Key, group => group.ToList(), StringComparer.Ordinal);
        if (byKey.Count == 0)
        {
            return new Dictionary<string, CatalogSkillMatch>(StringComparer.Ordinal);
        }

        var keys = byKey.Keys.ToList();
        var visible = db.Skills.AsNoTracking().Where(s => s.IsApproved || s.CreatedByUserId == userId);
        var byAlias = await (from alias in db.SkillAliases.AsNoTracking()
                             join skill in visible on alias.SkillId equals skill.Id
                             where keys.Contains(alias.Alias)
                             select new { alias.Alias, skill.Id, skill.Name })
            .ToListAsync(cancellationToken);

        // The user's own skills have no alias rows: match them by name.
        var own = userId is null
            ? []
            : await db.Skills.AsNoTracking()
                .Where(s => !s.IsApproved && s.CreatedByUserId == userId)
                .Select(s => new { s.Id, s.Name })
                .ToListAsync(cancellationToken);

        var result = new Dictionary<string, CatalogSkillMatch>(StringComparer.Ordinal);
        foreach (var (key, given) in byKey)
        {
            CatalogSkillMatch? found = null;
            if (byAlias.FirstOrDefault(a => a.Alias == key) is { } alias)
            {
                found = new CatalogSkillMatch(alias.Id, alias.Name);
            }
            else if (own.FirstOrDefault(s => Skill.ToAliasKey(s.Name) == key) is { } mine)
            {
                found = new CatalogSkillMatch(mine.Id, mine.Name);
            }

            if (found is not null)
            {
                foreach (var name in given)
                {
                    result[name] = found;
                }
            }
        }

        return result;
    }
}
