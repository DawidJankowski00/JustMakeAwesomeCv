using System.Text.RegularExpressions;
using Jmac.Modules.Profile.Domain;
using Jmac.Modules.Profile.Persistence;
using Jmac.SharedKernel.Contracts;
using Jmac.SharedKernel.Users;
using Microsoft.EntityFrameworkCore;

namespace Jmac.Modules.Profile.Features;

/// <summary>Matches names against the catalogue for other modules (read only: nothing is added).</summary>
internal sealed partial class SkillCatalog(ProfileDbContext db, ICurrentUser currentUser) : ISkillCatalog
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

    public async Task<IReadOnlyList<IReadOnlyList<CatalogSkillMatch>>> FindInTextsAsync(
        IReadOnlyList<string> texts, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(texts);
        if (texts.All(string.IsNullOrWhiteSpace))
        {
            return texts.Select(_ => (IReadOnlyList<CatalogSkillMatch>)[]).ToList();
        }

        // The catalogue is read once for all texts.
        var userId = currentUser.UserId;
        var visible = db.Skills.AsNoTracking().Where(s => s.IsApproved || s.CreatedByUserId == userId);
        var aliases = await (from alias in db.SkillAliases.AsNoTracking()
                             join skill in visible on alias.SkillId equals skill.Id
                             select new { alias.Alias, skill.Id, skill.Name })
            .ToListAsync(cancellationToken);
        var own = userId is null
            ? []
            : await db.Skills.AsNoTracking()
                .Where(s => !s.IsApproved && s.CreatedByUserId == userId)
                .Select(s => new { Alias = s.Name, s.Id, s.Name })
                .ToListAsync(cancellationToken);
        var candidates = aliases.Concat(own.Select(o => new { Alias = Skill.ToAliasKey(o.Alias), o.Id, o.Name }))
            .Where(a => IsSpecific(a.Alias))
            .ToList();

        return texts.Select(text =>
        {
            var normalized = " " + SplitJoinedNames(Skill.ToAliasKey(text ?? string.Empty)) + " ";
            return (IReadOnlyList<CatalogSkillMatch>)candidates
                .Where(a => ContainsWord(normalized, a.Alias))
                .GroupBy(a => a.Id)
                .Select(g => new CatalogSkillMatch(g.Key, g.First().Name))
                .ToList();
        }).ToList();
    }

    /// <summary>
    /// "c#.net" and "c++.net" are two names written together: a space before the ".net" lets both be found
    /// ("asp.net" or "node.js" stay one name, as there the dot follows a letter).
    /// </summary>
    private static string SplitJoinedNames(string text) => JoinedNames().Replace(text, "$1 .");

    [GeneratedRegex(@"([#+])\.(?=[a-z])")]
    private static partial Regex JoinedNames();

    /// <summary>
    /// Aliases of one or two plain letters ("c", "r", "go") are also ordinary words or letters in a
    /// sentence; they are left out of text search to avoid flagging normal prose.
    /// </summary>
    private static bool IsSpecific(string alias) => alias.Length > 2 || !alias.All(char.IsLetter);

    /// <summary>The alias as a whole word: not part of a longer name ("java" in "javascript", "c#" in "c#.net").</summary>
    private static bool ContainsWord(string text, string alias)
    {
        for (var index = text.IndexOf(alias, StringComparison.Ordinal); index >= 0; index = text.IndexOf(alias, index + 1, StringComparison.Ordinal))
        {
            var before = text[index - 1];
            var end = index + alias.Length;
            var after = end < text.Length ? text[end] : ' ';
            var afterNext = end + 1 < text.Length ? text[end + 1] : ' ';

            // A full stop ends a sentence ("... in C#."), but not inside a name (".NET", "Node.js").
            var endsWord = !IsNamePart(after) && !(after == '.' && char.IsLetterOrDigit(afterNext));
            if (!IsNamePart(before) && endsWord)
            {
                return true;
            }
        }

        return false;
    }

    private static bool IsNamePart(char c) => char.IsLetterOrDigit(c) || c is '+' or '#' or '-' or '_';
}
