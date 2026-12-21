using System.Text.RegularExpressions;
using Jmac.SharedKernel.Contracts;

namespace Jmac.Modules.Ai.Features;

/// <summary>What the profile shows the user knows, and which technologies of a text are outside it.</summary>
internal sealed partial class ProfileTechnologies(IProfileLibraryReader profile, ISkillCatalog catalog) : IProfileTechnologies
{
    /// <summary>
    /// The skills of the profile, and the technologies named on its positions and projects. The same set decides the match
    /// score, the refusals of a tailored CV and the warnings of an edited one.
    /// </summary>
    public async Task<HashSet<Guid>> KnownAsync(ProfileLibrarySnapshot library, CancellationToken cancellationToken)
    {
        var techNames = library.Experiences.Select(e => e.Tech).Concat(library.Projects.Select(p => p.Tech))
            .Where(tech => !string.IsNullOrWhiteSpace(tech))
            .SelectMany(tech => TechSeparators().Split(tech!))
            .Select(name => name.Trim())
            .Where(name => name.Length > 0)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
        var known = library.Skills.Select(s => s.SkillId).ToHashSet();
        foreach (var match in (await catalog.MatchAsync(techNames, cancellationToken)).Values)
        {
            known.Add(match.Id);
        }

        return known;
    }

    public async Task<IReadOnlyList<IReadOnlyList<string>>> FindAddedOutsideProfileAsync(
        IReadOnlyList<TechnologyText> before, IReadOnlyList<TechnologyText> after, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(before);
        ArgumentNullException.ThrowIfNull(after);

        // A text that was there before adds nothing: most of the CV is not searched again.
        var old = before.Select(text => text.Text).ToHashSet(StringComparer.Ordinal);
        var changed = after.Select((text, index) => (text, index)).Where(t => !old.Contains(t.text.Text)).ToList();
        var result = after.Select(_ => (IReadOnlyList<string>)[]).ToArray();
        if (changed.Count == 0)
        {
            return result;
        }

        var found = await FindAsync([.. changed.Select(t => t.text), .. before], cancellationToken);
        var named = found.Skip(changed.Count).SelectMany(matches => matches.Select(m => m.Id)).ToHashSet();
        if (found.Take(changed.Count).All(matches => matches.All(m => named.Contains(m.Id))))
        {
            return result;
        }

        var known = await KnownAsync(await profile.LoadAsync(cancellationToken), cancellationToken);
        for (var i = 0; i < changed.Count; i++)
        {
            result[changed[i].index] = [.. found[i].Where(m => !named.Contains(m.Id) && !known.Contains(m.Id)).Select(m => m.Name)];
        }

        return result;
    }

    /// <summary>The technologies named in each text; in a list also its names one by one, because a search in prose leaves out the short ones.</summary>
    private async Task<List<List<CatalogSkillMatch>>> FindAsync(List<TechnologyText> texts, CancellationToken cancellationToken)
    {
        var names = texts
            .Select(text => text.IsList ? ListSeparators().Split(text.Text).Select(name => name.Trim(' ', '\t', '-', '*')).Where(name => name.Length > 0).ToList() : [])
            .ToList();
        var byName = await catalog.MatchAsync(names.SelectMany(n => n).Distinct(StringComparer.Ordinal).ToList(), cancellationToken);
        var inTexts = await catalog.FindInTextsAsync(texts.Select(t => t.Text).ToList(), cancellationToken);
        return inTexts
            .Select((matches, i) => matches
                .Concat(names[i].Where(byName.ContainsKey).Select(name => byName[name]))
                .DistinctBy(match => match.Id)
                .ToList())
            .ToList();
    }

    [GeneratedRegex(@"[,;/|]|\s+and\s+|\s+i\s+")]
    private static partial Regex TechSeparators();

    /// <summary>As in a skills field: "Languages: C#, Go" on one line, "Tools: Docker" on the next.</summary>
    [GeneratedRegex(@"[,;/|:•\r\n]|\s+and\s+|\s+i\s+|\s+-\s+")]
    private static partial Regex ListSeparators();
}
