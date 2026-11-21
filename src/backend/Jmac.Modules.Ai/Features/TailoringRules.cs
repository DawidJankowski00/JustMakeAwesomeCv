using Jmac.SharedKernel.Contracts;

namespace Jmac.Modules.Ai.Features;

/// <summary>
/// The server's checks of a tailoring proposal, the same for the server model and for a proposal from
/// another provider: every ID must be a fact of the user's library, a bullet must belong to its position
/// and an element to its project. Within that, the proposal is trimmed to one-page limits and its texts
/// are cleaned. The AI selects facts; it never adds one.
/// </summary>
internal static class TailoringRules
{
    public const int MaxExperiences = 12;
    public const int MaxBulletsPerExperience = 6;
    public const int MaxProjects = 4;
    public const int MaxElementsPerProject = 6;
    public const int MaxSkillGroups = 8;
    public const int MaxSkills = 40;
    public const int MaxCertifications = 10;

    /// <summary>The model's answer with its short IDs as library IDs; short IDs the library does not have are listed.</summary>
    public static (TailoringSelection Selection, List<string> Invalid) FromOutput(TailoringOutput output, TailoringLibrary library)
    {
        var invalid = new List<string>();
        Guid Map(string? shortId)
        {
            if (library.Resolve(shortId) is { } id)
            {
                return id;
            }

            invalid.Add(shortId ?? "(empty)");
            return Guid.Empty;
        }

        var selection = new TailoringSelection(
            output.Title,
            output.Summary,
            (output.SkillGroups ?? []).Select(group => new SkillGroupSelection(group.Category, (group.SkillIds ?? []).Select(Map).ToList())).ToList(),
            (output.Experiences ?? []).Select(e => new ExperienceSelection(Map(e.ExperienceId), (e.BulletIds ?? []).Select(Map).ToList())).ToList(),
            (output.Projects ?? []).Select(p => new ProjectSelection(Map(p.ProjectId), (p.ElementIds ?? []).Select(Map).ToList())).ToList(),
            (output.CertificationIds ?? []).Select(Map).ToList(),
            output.Notes ?? []);
        return (selection, invalid);
    }

    /// <summary>
    /// Checks every ID against the library and returns the proposal in library terms: positions and
    /// certificates in CV order, projects and bullets in the proposed order, duplicates removed, limits
    /// applied, texts cleaned. IDs that are not facts of the library (or not of their position or
    /// project) are listed in <c>Invalid</c>; IDs mapped from unknown short IDs (empty) are left out.
    /// </summary>
    public static (TailoringSelection Selection, List<string> Invalid) Normalize(TailoringSelection proposal, ProfileLibrarySnapshot library)
    {
        ArgumentNullException.ThrowIfNull(proposal);
        var invalid = new List<string>();
        bool Known(Guid id, IEnumerable<Guid> allowed)
        {
            if (id == Guid.Empty)
            {
                return false;
            }

            if (allowed.Contains(id))
            {
                return true;
            }

            invalid.Add(id.ToString());
            return false;
        }

        var experiences = library.Experiences
            .Select(experience => (experience, chosen: proposal.Experiences.FirstOrDefault(e => e.ExperienceId == experience.Id)))
            .Where(pair => pair.chosen is not null)
            .Select(pair => new ExperienceSelection(
                pair.experience.Id,
                pair.chosen!.BulletIds.Where(id => Known(id, pair.experience.Bullets.Select(b => b.Id))).Distinct().Take(MaxBulletsPerExperience).ToList()))
            .Take(MaxExperiences)
            .ToList();
        foreach (var chosen in proposal.Experiences.Where(e => library.Experiences.All(x => x.Id != e.ExperienceId)))
        {
            Known(chosen.ExperienceId, []);
        }

        var projects = proposal.Projects
            .Where(chosen => Known(chosen.ProjectId, library.Projects.Select(p => p.Id)))
            .DistinctBy(chosen => chosen.ProjectId)
            .Select(chosen =>
            {
                var project = library.Projects.Single(p => p.Id == chosen.ProjectId);
                return new ProjectSelection(
                    project.Id,
                    chosen.ElementIds.Where(id => Known(id, project.Elements.Select(e => e.Id))).Distinct().Take(MaxElementsPerProject).ToList());
            })
            .Take(MaxProjects)
            .ToList();

        var skillIds = library.Skills.Select(s => s.SkillId).ToHashSet();
        var usedSkills = new HashSet<Guid>();
        var skillGroups = proposal.SkillGroups
            .Select(group => new SkillGroupSelection(
                AiText.Plain(group.Category, 40) ?? "Skills",
                group.SkillIds.Where(id => Known(id, skillIds) && usedSkills.Add(id)).ToList()))
            .Where(group => group.SkillIds.Count > 0)
            .Take(MaxSkillGroups)
            .ToList();
        var skillCount = 0;
        skillGroups = skillGroups
            .Select(group => group with { SkillIds = group.SkillIds.TakeWhile(_ => ++skillCount <= MaxSkills).ToList() })
            .Where(group => group.SkillIds.Count > 0)
            .ToList();

        var certificationIds = proposal.CertificationIds.Where(id => Known(id, library.Certifications.Select(c => c.Id))).ToHashSet();
        var certifications = library.Certifications.Where(c => certificationIds.Contains(c.Id)).Select(c => c.Id).Take(MaxCertifications).ToList();

        var selection = new TailoringSelection(
            AiText.Plain(proposal.Title, 120),
            AiText.Plain(proposal.Summary, 1500),
            skillGroups,
            experiences,
            projects,
            certifications,
            proposal.Notes.Select(note => AiText.Plain(note, 300)).OfType<string>().Take(10).ToList());
        return (selection, invalid);
    }
}
