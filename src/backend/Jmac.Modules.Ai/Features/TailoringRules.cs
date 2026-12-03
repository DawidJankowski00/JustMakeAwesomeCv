using System.Text.RegularExpressions;
using Jmac.SharedKernel.Contracts;

namespace Jmac.Modules.Ai.Features;

/// <summary>
/// The server's checks of a tailoring proposal, the same for the server model and for a proposal from
/// another provider: every ID must be a fact of the user's library, a bullet must belong to its position
/// and an element to its project. Within that, the proposal is trimmed to one-page limits and its texts
/// are cleaned. The AI selects facts; it never adds one.
/// </summary>
internal static partial class TailoringRules
{
    public const int MaxExperiences = 12;
    public const int MaxBulletsPerExperience = 6;
    public const int MaxProjects = 4;
    public const int MaxElementsPerProject = 6;
    public const int MaxSkillGroups = 8;
    public const int MaxSkills = 40;
    public const int MaxCertifications = 10;
    public const int MaxTitleLength = 120;
    public const int MaxSummaryLength = 1500;

    /// <summary>
    /// What makes a proposal longer than one page, as "what: how many (at most N)". The server's own model is trimmed to
    /// these limits; a proposal saved as a draft is refused instead, so the one who made it shortens it.
    /// </summary>
    public static List<string> TooLong(TailoringSelection proposal)
    {
        ArgumentNullException.ThrowIfNull(proposal);
        var problems = new List<string>();
        void Check(string what, int count, int max)
        {
            if (count > max)
            {
                problems.Add($"{what}: {count} (at most {max})");
            }
        }

        Check("title characters", proposal.Title?.Trim().Length ?? 0, MaxTitleLength);
        Check("summary characters", proposal.Summary?.Trim().Length ?? 0, MaxSummaryLength);
        Check("positions", proposal.Experiences.Select(e => e.ExperienceId).Distinct().Count(), MaxExperiences);
        foreach (var position in proposal.Experiences.GroupBy(e => e.ExperienceId))
        {
            Check($"bullets of position {position.Key}", position.SelectMany(e => e.BulletIds).Distinct().Count(), MaxBulletsPerExperience);
        }

        Check("projects", proposal.Projects.Select(p => p.ProjectId).Distinct().Count(), MaxProjects);
        foreach (var project in proposal.Projects.GroupBy(p => p.ProjectId))
        {
            Check($"elements of project {project.Key}", project.SelectMany(p => p.ElementIds).Distinct().Count(), MaxElementsPerProject);
        }

        Check("skill groups", proposal.SkillGroups.Count, MaxSkillGroups);
        Check("skills", proposal.SkillGroups.SelectMany(g => g.SkillIds).Distinct().Count(), MaxSkills);
        Check("certificates", proposal.CertificationIds.Distinct().Count(), MaxCertifications);
        return problems;
    }

    /// <summary>
    /// The model's answer in library IDs. Short IDs the library does not have are listed and left out (a
    /// position or project with an unknown ID is left out with its rows); missing values are ignored.
    /// </summary>
    public static (TailoringSelection Selection, List<string> Invalid) FromOutput(TailoringOutput output, TailoringLibrary library)
    {
        ArgumentNullException.ThrowIfNull(output);
        var invalid = new List<string>();
        List<Guid> Map(IEnumerable<string?>? shortIds)
        {
            var ids = new List<Guid>();
            foreach (var shortId in shortIds ?? [])
            {
                if (library.Resolve(shortId) is { } id)
                {
                    ids.Add(id);
                }
                else
                {
                    invalid.Add(shortId ?? "(empty)");
                }
            }

            return ids;
        }

        Guid? One(string? shortId)
        {
            var id = library.Resolve(shortId);
            if (id is null)
            {
                invalid.Add(shortId ?? "(empty)");
            }

            return id;
        }

        var experiences = new List<ExperienceSelection>();
        foreach (var experience in (output.Experiences ?? []).OfType<TailoringOutputExperience>())
        {
            var bullets = Map(experience.BulletIds);
            if (One(experience.ExperienceId) is { } id)
            {
                experiences.Add(new ExperienceSelection(id, bullets));
            }
        }

        var projects = new List<ProjectSelection>();
        foreach (var project in (output.Projects ?? []).OfType<TailoringOutputProject>())
        {
            var elements = Map(project.ElementIds);
            if (One(project.ProjectId) is { } id)
            {
                projects.Add(new ProjectSelection(id, elements));
            }
        }

        var selection = new TailoringSelection(
            output.Title,
            output.Summary,
            (output.SkillGroups ?? []).OfType<TailoringOutputSkillGroup>()
                .Select(group => new SkillGroupSelection(group.Category ?? string.Empty, Map(group.SkillIds))).ToList(),
            experiences,
            projects,
            Map(output.CertificationIds),
            (output.Notes ?? []).OfType<string>().ToList());
        return (selection, invalid);
    }

    /// <summary>
    /// Checks every ID against the library and returns the proposal in library terms: positions and
    /// certificates in CV order, projects and bullets in the proposed order, duplicates merged, limits
    /// applied, texts cleaned. Every ID that is not a fact of the library (or not of its position or
    /// project), the empty ID included, is listed in <c>Invalid</c>.
    /// </summary>
    public static (TailoringSelection Selection, List<string> Invalid) Normalize(TailoringSelection proposal, ProfileLibrarySnapshot library)
    {
        ArgumentNullException.ThrowIfNull(proposal);
        var invalid = new List<string>();
        bool Known(Guid id, IEnumerable<Guid> allowed)
        {
            if (id != Guid.Empty && allowed.Contains(id))
            {
                return true;
            }

            invalid.Add(id.ToString());
            return false;
        }

        // A position or project proposed twice: all its rows are checked and merged, in proposed order.
        var chosenExperiences = proposal.Experiences.OfType<ExperienceSelection>()
            .Where(chosen => Known(chosen.ExperienceId, library.Experiences.Select(e => e.Id)))
            .GroupBy(chosen => chosen.ExperienceId)
            .ToDictionary(group => group.Key, group => group.SelectMany(chosen => chosen.BulletIds ?? []).ToList());
        var experiences = library.Experiences
            .Where(experience => chosenExperiences.ContainsKey(experience.Id))
            .Select(experience => new ExperienceSelection(
                experience.Id,
                chosenExperiences[experience.Id].Where(id => Known(id, experience.Bullets.Select(b => b.Id))).Distinct().Take(MaxBulletsPerExperience).ToList()))
            .Take(MaxExperiences)
            .ToList();

        var projects = proposal.Projects.OfType<ProjectSelection>()
            .Where(chosen => Known(chosen.ProjectId, library.Projects.Select(p => p.Id)))
            .GroupBy(chosen => chosen.ProjectId)
            .Select(group =>
            {
                var project = library.Projects.Single(p => p.Id == group.Key);
                return new ProjectSelection(
                    project.Id,
                    group.SelectMany(chosen => chosen.ElementIds ?? [])
                        .Where(id => Known(id, project.Elements.Select(e => e.Id))).Distinct().Take(MaxElementsPerProject).ToList());
            })
            .Take(MaxProjects)
            .ToList();

        var skillIds = library.Skills.Select(s => s.SkillId).ToHashSet();
        var usedSkills = new HashSet<Guid>();
        var skillCount = 0;
        var skillGroups = proposal.SkillGroups.OfType<SkillGroupSelection>()
            .Select(group => new SkillGroupSelection(
                AiText.Plain(group.Category, 40) ?? "Skills",
                (group.SkillIds ?? []).Where(id => Known(id, skillIds) && usedSkills.Add(id)).ToList()))
            .Where(group => group.SkillIds.Count > 0)
            .Take(MaxSkillGroups)
            .Select(group => group with { SkillIds = group.SkillIds.TakeWhile(_ => ++skillCount <= MaxSkills).ToList() })
            .Where(group => group.SkillIds.Count > 0)
            .ToList();

        var certificationIds = proposal.CertificationIds.Where(id => Known(id, library.Certifications.Select(c => c.Id))).ToHashSet();
        var certifications = library.Certifications.Where(c => certificationIds.Contains(c.Id)).Select(c => c.Id).Take(MaxCertifications).ToList();

        var selection = new TailoringSelection(
            AiText.Plain(proposal.Title, MaxTitleLength),
            AiText.Plain(proposal.Summary, MaxSummaryLength),
            skillGroups,
            experiences,
            projects,
            certifications,
            proposal.Notes.Select(note => AiText.Plain(note, 300)).OfType<string>().Take(10).ToList());
        return (selection, invalid);
    }

    /// <summary>
    /// The IDs to name in the retry message. They come from the model's answer (so possibly from text in
    /// the offer): only short ID characters are kept, each is quoted and short, and the list is capped,
    /// so the message cannot carry instructions.
    /// </summary>
    public static string DescribeForRetry(IEnumerable<string> ids) =>
        string.Join(", ", ids
            .Select(id => NotIdCharacter().Replace(id, string.Empty))
            .Select(id => id.Length > 12 ? id[..12] : id)
            .Where(id => id.Length > 0)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Take(20)
            .Select(id => $"\"{id}\""));

    [GeneratedRegex("[^A-Za-z0-9]")]
    private static partial Regex NotIdCharacter();
}
