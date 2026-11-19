using Jmac.Modules.Profile.Domain;
using Jmac.Modules.Profile.Persistence;
using Jmac.SharedKernel;
using Jmac.SharedKernel.Users;
using Microsoft.EntityFrameworkCore;

namespace Jmac.Modules.Profile.Features;

/// <summary>Reads the library and resolves skill names against the catalogue.</summary>
public sealed class ProfileLibrary(ProfileDbContext db, ICurrentUser currentUser, IIdGenerator ids)
{
    public async Task<ProfileResponse> LoadAsync(CancellationToken cancellationToken)
    {
        var skills = await (from userSkill in db.UserSkills.AsNoTracking()
                            join skill in db.Skills.AsNoTracking() on userSkill.SkillId equals skill.Id
                            orderby userSkill.IsHighlighted descending, skill.Name
                            select new UserSkillResponse(
                                userSkill.Id,
                                new SkillResponse(skill.Id, skill.Slug, skill.Name, skill.Category, skill.IsApproved),
                                userSkill.Level, userSkill.YearsOfExperience, userSkill.LastUsedYear, userSkill.IsHighlighted, userSkill.Note))
            .ToListAsync(cancellationToken);

        var experiences = await db.Experiences.AsNoTracking().OrderBy(e => e.SortOrder).ToListAsync(cancellationToken);
        var bullets = (await db.ExperienceBullets.AsNoTracking().ToListAsync(cancellationToken)).ToLookup(b => b.ExperienceId);
        var projects = await db.Projects.AsNoTracking().OrderBy(p => p.SortOrder).ToListAsync(cancellationToken);
        var elements = (await db.ProjectElements.AsNoTracking().ToListAsync(cancellationToken)).ToLookup(e => e.ProjectId);
        var certifications = await db.Certifications.AsNoTracking().OrderBy(c => c.SortOrder).ToListAsync(cancellationToken);
        var educations = await db.Educations.AsNoTracking().OrderBy(e => e.SortOrder).ToListAsync(cancellationToken);
        var languages = await db.Languages.AsNoTracking().OrderBy(l => l.SortOrder).ToListAsync(cancellationToken);

        return new ProfileResponse(
            skills,
            experiences.Select(e => e.ToResponse(bullets[e.Id])).ToList(),
            projects.Select(p => p.ToResponse(elements[p.Id])).ToList(),
            certifications.Select(c => c.ToResponse()).ToList(),
            educations.Select(e => e.ToResponse()).ToList(),
            languages.Select(l => l.ToResponse()).ToList());
    }

    /// <summary>
    /// Finds a catalogue skill by alias, name or slug. Unknown names are added to the catalogue as
    /// unapproved entries owned by the user, so free-text skills from CVMaker are never lost.
    /// </summary>
    public async Task<(Skill Skill, bool Created)> ResolveAsync(string name, string? category, CancellationToken cancellationToken)
    {
        var aliasKey = Skill.ToAliasKey(name);
        var slug = Skill.ToSlug(name);

        var skill = await (from alias in db.SkillAliases
                           join s in db.Skills on alias.SkillId equals s.Id
                           where alias.Alias == aliasKey
                           select s).FirstOrDefaultAsync(cancellationToken)
            ?? await db.Skills.FirstOrDefaultAsync(s => s.Slug == slug, cancellationToken)
            ?? db.Skills.Local.FirstOrDefault(s => s.Slug == slug);

        if (skill is not null)
        {
            return (skill, false);
        }

        skill = new Skill(ids.NewId(), slug.Length > 0 ? slug : ids.NewId().ToString("N"), name, category ?? "other", isApproved: false, currentUser.UserId);
        db.Skills.Add(skill);
        db.SkillAliases.Add(new SkillAlias(name, skill.Id));
        return (skill, true);
    }

    /// <summary>
    /// Synchronizes child rows with the request: rows with a known ID are updated (keeping their ID),
    /// rows without an ID are created, rows that are no longer listed are removed.
    /// </summary>
    public static void SyncChildren<TChild, TRequest>(
        DbSet<TChild> set,
        IReadOnlyList<TChild> existing,
        IReadOnlyList<TRequest> requested,
        Func<TRequest, Guid?> idOf,
        Func<TChild> create,
        Action<TChild, TRequest, int> update)
        where TChild : class, IOrderedText
    {
        var byId = existing.ToDictionary(child => child.Id);
        var kept = new HashSet<Guid>();

        for (var index = 0; index < requested.Count; index++)
        {
            var request = requested[index];
            if (idOf(request) is { } id && byId.TryGetValue(id, out var child))
            {
                kept.Add(id);
            }
            else
            {
                child = create();
                set.Add(child);
            }

            update(child, request, index);
        }

        set.RemoveRange(existing.Where(child => !kept.Contains(child.Id)));
    }
}

internal static class ProfileMapping
{
    public static ExperienceResponse ToResponse(this Experience e, IEnumerable<ExperienceBullet> bullets) => new(
        e.Id, e.Role, e.Company, e.Location, e.Start, e.End, e.StartDate, e.EndDate, e.Summary, e.Tech, e.SortOrder,
        bullets.OrderBy(b => b.SortOrder).Select(b => new TextItemResponse(b.Id, b.TextPl, b.TextEn, b.SortOrder)).ToList());

    public static ProjectResponse ToResponse(this Project p, IEnumerable<ProjectElement> elements) => new(
        p.Id, p.Name, p.Link, p.DescriptionPl, p.DescriptionEn, p.Tech, p.IsPublic, p.SortOrder,
        elements.OrderBy(e => e.SortOrder).Select(e => new ProjectElementResponse(e.Id, e.TextPl, e.TextEn, e.Kind, e.SortOrder)).ToList());

    public static CertificationResponse ToResponse(this Certification c) =>
        new(c.Id, c.Name, c.Issuer, c.Date, c.CredentialUrl, c.ExpiresAt, c.SortOrder);

    public static EducationResponse ToResponse(this Education e) =>
        new(e.Id, e.Degree, e.School, e.Start, e.End, e.Location, e.Description, e.SortOrder);

    public static LanguageResponse ToResponse(this SpokenLanguage l) => new(l.Id, l.Name, l.Level, l.SortOrder);

    public static SkillResponse ToResponse(this Skill s) => new(s.Id, s.Slug, s.Name, s.Category, s.IsApproved);
}
