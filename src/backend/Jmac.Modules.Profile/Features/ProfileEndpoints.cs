using System.Text.Json;
using Jmac.Endpoints;
using Jmac.Modules.Profile.Domain;
using Jmac.Modules.Profile.Persistence;
using Jmac.SharedKernel;
using Jmac.SharedKernel.Results;
using Jmac.SharedKernel.Users;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;

namespace Jmac.Modules.Profile.Features;

internal static class ProfileEndpoints
{
    public static RouteGroupBuilder MapProfileEndpoints(this RouteGroupBuilder api)
    {
        api.MapGet("/skills/search", SearchSkillsAsync).WithTags("Profile").WithName("SearchSkills")
            .WithSummary("Searches the technology catalogue by name or alias.").RequireAuthorization();

        var profile = api.MapGroup("/profile").WithTags("Profile").RequireAuthorization();
        profile.MapGet("/", GetAsync).WithName("GetProfile").WithSummary("Returns the whole profile library.");
        profile.MapPut("/skills", ReplaceSkillsAsync).WithName("ReplaceSkills").Produces<List<UserSkillResponse>>().Validate<ReplaceSkillsRequest>();

        profile.MapPost("/experiences", CreateExperienceAsync).WithName("CreateExperience").Produces<ExperienceResponse>(StatusCodes.Status201Created).Validate<ExperienceRequest>();
        profile.MapPut("/experiences/{id:guid}", UpdateExperienceAsync).WithName("UpdateExperience").Produces<ExperienceResponse>().ProducesProblem(StatusCodes.Status404NotFound).Validate<ExperienceRequest>();
        profile.MapDelete("/experiences/{id:guid}", (Guid id, ProfileDbContext db, CancellationToken ct) => DeleteAsync(db.Experiences, id, ct))
            .WithName("DeleteExperience").Produces(StatusCodes.Status204NoContent).ProducesProblem(StatusCodes.Status404NotFound);

        profile.MapPost("/projects", CreateProjectAsync).WithName("CreateProject").Produces<ProjectResponse>(StatusCodes.Status201Created).Validate<ProjectRequest>();
        profile.MapPut("/projects/{id:guid}", UpdateProjectAsync).WithName("UpdateProject").Produces<ProjectResponse>().ProducesProblem(StatusCodes.Status404NotFound).Validate<ProjectRequest>();
        profile.MapDelete("/projects/{id:guid}", (Guid id, ProfileDbContext db, CancellationToken ct) => DeleteAsync(db.Projects, id, ct))
            .WithName("DeleteProject").Produces(StatusCodes.Status204NoContent).ProducesProblem(StatusCodes.Status404NotFound);

        profile.MapPost("/certifications", CreateCertificationAsync).WithName("CreateCertification").Produces<CertificationResponse>(StatusCodes.Status201Created).Validate<CertificationRequest>();
        profile.MapPut("/certifications/{id:guid}", UpdateCertificationAsync).WithName("UpdateCertification").Produces<CertificationResponse>().ProducesProblem(StatusCodes.Status404NotFound).Validate<CertificationRequest>();
        profile.MapDelete("/certifications/{id:guid}", (Guid id, ProfileDbContext db, CancellationToken ct) => DeleteAsync(db.Certifications, id, ct))
            .WithName("DeleteCertification").Produces(StatusCodes.Status204NoContent).ProducesProblem(StatusCodes.Status404NotFound);

        profile.MapPost("/educations", CreateEducationAsync).WithName("CreateEducation").Produces<EducationResponse>(StatusCodes.Status201Created).Validate<EducationRequest>();
        profile.MapPut("/educations/{id:guid}", UpdateEducationAsync).WithName("UpdateEducation").Produces<EducationResponse>().ProducesProblem(StatusCodes.Status404NotFound).Validate<EducationRequest>();
        profile.MapDelete("/educations/{id:guid}", (Guid id, ProfileDbContext db, CancellationToken ct) => DeleteAsync(db.Educations, id, ct))
            .WithName("DeleteEducation").Produces(StatusCodes.Status204NoContent).ProducesProblem(StatusCodes.Status404NotFound);

        profile.MapPost("/languages", CreateLanguageAsync).WithName("CreateLanguage").Produces<LanguageResponse>(StatusCodes.Status201Created).Validate<LanguageRequest>();
        profile.MapPut("/languages/{id:guid}", UpdateLanguageAsync).WithName("UpdateLanguage").Produces<LanguageResponse>().ProducesProblem(StatusCodes.Status404NotFound).Validate<LanguageRequest>();
        profile.MapDelete("/languages/{id:guid}", (Guid id, ProfileDbContext db, CancellationToken ct) => DeleteAsync(db.Languages, id, ct))
            .WithName("DeleteLanguage").Produces(StatusCodes.Status204NoContent).ProducesProblem(StatusCodes.Status404NotFound);

        profile.MapPost("/import-cvmaker", ImportAsync).WithName("ImportCvMaker").Produces<ImportResult>()
            .WithSummary("Splits a CVMaker JSON document into the profile library. With replace=true the library is cleared first.");

        return api;
    }

    private static async Task<Ok<List<SkillResponse>>> SearchSkillsAsync(
        ProfileDbContext db, ICurrentUser currentUser, string? q, int? limit, CancellationToken cancellationToken)
    {
        var take = Math.Clamp(limit ?? 20, 1, 50);
        var userId = currentUser.UserId;
        var visible = db.Skills.AsNoTracking().Where(s => s.IsApproved || s.CreatedByUserId == userId);

        if (string.IsNullOrWhiteSpace(q))
        {
            return TypedResults.Ok(await visible.OrderBy(s => s.Name).Take(take).Select(s => s.ToResponse()).ToListAsync(cancellationToken));
        }

        var key = Skill.ToAliasKey(q);
        var prefix = $"{key.Replace("[", "[[]", StringComparison.Ordinal).Replace("%", "[%]", StringComparison.Ordinal).Replace("_", "[_]", StringComparison.Ordinal)}%";
        var matches = await (from alias in db.SkillAliases.AsNoTracking()
                             join skill in visible on alias.SkillId equals skill.Id
                             where EF.Functions.Like(alias.Alias, prefix)
                             select new { skill, Exact = alias.Alias == key })
            .ToListAsync(cancellationToken);

        // Private skills have no alias rows; match them by name.
        var namePrefix = $"{q.Trim().Replace("[", "[[]", StringComparison.Ordinal).Replace("%", "[%]", StringComparison.Ordinal).Replace("_", "[_]", StringComparison.Ordinal)}%";
        var own = await db.Skills.AsNoTracking()
            .Where(s => !s.IsApproved && s.CreatedByUserId == userId && EF.Functions.Like(s.Name, namePrefix))
            .Take(take)
            .ToListAsync(cancellationToken);
        matches.AddRange(own.Select(s => new { skill = s, Exact = string.Equals(Skill.ToAliasKey(s.Name), key, StringComparison.Ordinal) }));

        var result = matches
            .GroupBy(m => m.skill.Id)
            .Select(g => (Skill: g.First().skill, Exact: g.Any(m => m.Exact)))
            .OrderByDescending(m => m.Exact)
            .ThenBy(m => m.Skill.Name.Length)
            .ThenBy(m => m.Skill.Name, StringComparer.OrdinalIgnoreCase)
            .Take(take)
            .Select(m => m.Skill.ToResponse())
            .ToList();
        return TypedResults.Ok(result);
    }

    private static async Task<Ok<ProfileResponse>> GetAsync(ProfileLibrary library, CancellationToken cancellationToken) =>
        TypedResults.Ok(await library.LoadAsync(cancellationToken));

    private static async Task<IResult> ReplaceSkillsAsync(
        ReplaceSkillsRequest request,
        ProfileDbContext db,
        ProfileLibrary library,
        ICurrentUser currentUser,
        IIdGenerator ids,
        CancellationToken cancellationToken)
    {
        var userId = currentUser.RequiredUserId;
        var existing = await db.UserSkills.ToListAsync(cancellationToken);
        var kept = new HashSet<Guid>();

        foreach (var item in request.Skills)
        {
            Guid skillId;
            if (item.SkillId is { } requestedId)
            {
                if (!await db.Skills.AnyAsync(s => s.Id == requestedId && (s.IsApproved || s.CreatedByUserId == userId), cancellationToken))
                {
                    return Error.Validation("skill_not_found", $"Skill {requestedId} does not exist.").ToProblem();
                }

                skillId = requestedId;
            }
            else
            {
                skillId = (await library.ResolveAsync(item.Name!, item.Category, cancellationToken)).Skill.Id;
            }

            if (!kept.Add(skillId))
            {
                continue;
            }

            var userSkill = existing.FirstOrDefault(s => s.SkillId == skillId);
            if (userSkill is null)
            {
                userSkill = new UserSkill(ids.NewId(), userId, skillId);
                db.UserSkills.Add(userSkill);
            }

            userSkill.Update(item.Level, item.YearsOfExperience, item.LastUsedYear, item.IsHighlighted, item.Note);
        }

        db.UserSkills.RemoveRange(existing.Where(s => !kept.Contains(s.SkillId)));
        await db.SaveChangesAsync(cancellationToken);
        return TypedResults.Ok((await library.LoadAsync(cancellationToken)).Skills);
    }

    private static Task<IResult> CreateExperienceAsync(
        ExperienceRequest request, ProfileDbContext db, ICurrentUser currentUser, IIdGenerator ids, CancellationToken cancellationToken)
    {
        var experience = new Experience(ids.NewId(), currentUser.RequiredUserId);
        db.Experiences.Add(experience);
        return SaveExperienceAsync(experience, [], request, db, currentUser, ids, created: true, cancellationToken);
    }

    private static async Task<IResult> UpdateExperienceAsync(
        Guid id, ExperienceRequest request, ProfileDbContext db, ICurrentUser currentUser, IIdGenerator ids, CancellationToken cancellationToken)
    {
        var experience = await db.Experiences.FirstOrDefaultAsync(e => e.Id == id, cancellationToken);
        if (experience is null)
        {
            return NotFound("experience", id);
        }

        var bullets = await db.ExperienceBullets.Where(b => b.ExperienceId == id).ToListAsync(cancellationToken);
        return await SaveExperienceAsync(experience, bullets, request, db, currentUser, ids, created: false, cancellationToken);
    }

    private static async Task<IResult> SaveExperienceAsync(
        Experience experience, List<ExperienceBullet> bullets, ExperienceRequest request, ProfileDbContext db,
        ICurrentUser currentUser, IIdGenerator ids, bool created, CancellationToken cancellationToken)
    {
        experience.Update(request.Role, request.Company, request.Location, request.Start, request.End,
            request.StartDate, request.EndDate, request.Summary, request.Tech, request.SortOrder);
        ProfileLibrary.SyncChildren(
            db.ExperienceBullets, bullets, request.Bullets, r => r.Id,
            () => new ExperienceBullet(ids.NewId(), currentUser.RequiredUserId, experience.Id),
            (bullet, r, index) => bullet.Update(r.TextPl, r.TextEn, index));
        await db.SaveChangesAsync(cancellationToken);

        var saved = await db.ExperienceBullets.AsNoTracking().Where(b => b.ExperienceId == experience.Id).ToListAsync(cancellationToken);
        var response = experience.ToResponse(saved);
        return created ? TypedResults.Created($"/api/v1/profile/experiences/{experience.Id}", response) : TypedResults.Ok(response);
    }

    private static Task<IResult> CreateProjectAsync(
        ProjectRequest request, ProfileDbContext db, ICurrentUser currentUser, IIdGenerator ids, CancellationToken cancellationToken)
    {
        var project = new Project(ids.NewId(), currentUser.RequiredUserId);
        db.Projects.Add(project);
        return SaveProjectAsync(project, [], request, db, currentUser, ids, created: true, cancellationToken);
    }

    private static async Task<IResult> UpdateProjectAsync(
        Guid id, ProjectRequest request, ProfileDbContext db, ICurrentUser currentUser, IIdGenerator ids, CancellationToken cancellationToken)
    {
        var project = await db.Projects.FirstOrDefaultAsync(p => p.Id == id, cancellationToken);
        if (project is null)
        {
            return NotFound("project", id);
        }

        var elements = await db.ProjectElements.Where(e => e.ProjectId == id).ToListAsync(cancellationToken);
        return await SaveProjectAsync(project, elements, request, db, currentUser, ids, created: false, cancellationToken);
    }

    private static async Task<IResult> SaveProjectAsync(
        Project project, List<ProjectElement> elements, ProjectRequest request, ProfileDbContext db,
        ICurrentUser currentUser, IIdGenerator ids, bool created, CancellationToken cancellationToken)
    {
        project.Update(request.Name, request.Link, request.DescriptionPl, request.DescriptionEn, request.Tech, request.IsPublic, request.SortOrder);
        ProfileLibrary.SyncChildren(
            db.ProjectElements, elements, request.Elements, r => r.Id,
            () => new ProjectElement(ids.NewId(), currentUser.RequiredUserId, project.Id),
            (element, r, index) => element.Update(r.TextPl, r.TextEn, r.Kind, index));
        await db.SaveChangesAsync(cancellationToken);

        var saved = await db.ProjectElements.AsNoTracking().Where(e => e.ProjectId == project.Id).ToListAsync(cancellationToken);
        var response = project.ToResponse(saved);
        return created ? TypedResults.Created($"/api/v1/profile/projects/{project.Id}", response) : TypedResults.Ok(response);
    }

    private static async Task<IResult> CreateCertificationAsync(
        CertificationRequest r, ProfileDbContext db, ICurrentUser currentUser, IIdGenerator ids, CancellationToken cancellationToken)
    {
        var certification = new Certification(ids.NewId(), currentUser.RequiredUserId);
        certification.Update(r.Name, r.Issuer, r.Date, r.CredentialUrl, r.ExpiresAt, r.SortOrder);
        db.Certifications.Add(certification);
        await db.SaveChangesAsync(cancellationToken);
        return TypedResults.Created($"/api/v1/profile/certifications/{certification.Id}", certification.ToResponse());
    }

    private static async Task<IResult> UpdateCertificationAsync(
        Guid id, CertificationRequest r, ProfileDbContext db, CancellationToken cancellationToken)
    {
        var certification = await db.Certifications.FirstOrDefaultAsync(c => c.Id == id, cancellationToken);
        if (certification is null)
        {
            return NotFound("certification", id);
        }

        certification.Update(r.Name, r.Issuer, r.Date, r.CredentialUrl, r.ExpiresAt, r.SortOrder);
        await db.SaveChangesAsync(cancellationToken);
        return TypedResults.Ok(certification.ToResponse());
    }

    private static async Task<IResult> CreateEducationAsync(
        EducationRequest r, ProfileDbContext db, ICurrentUser currentUser, IIdGenerator ids, CancellationToken cancellationToken)
    {
        var education = new Education(ids.NewId(), currentUser.RequiredUserId);
        education.Update(r.Degree, r.School, r.Start, r.End, r.Location, r.Description, r.SortOrder);
        db.Educations.Add(education);
        await db.SaveChangesAsync(cancellationToken);
        return TypedResults.Created($"/api/v1/profile/educations/{education.Id}", education.ToResponse());
    }

    private static async Task<IResult> UpdateEducationAsync(Guid id, EducationRequest r, ProfileDbContext db, CancellationToken cancellationToken)
    {
        var education = await db.Educations.FirstOrDefaultAsync(e => e.Id == id, cancellationToken);
        if (education is null)
        {
            return NotFound("education", id);
        }

        education.Update(r.Degree, r.School, r.Start, r.End, r.Location, r.Description, r.SortOrder);
        await db.SaveChangesAsync(cancellationToken);
        return TypedResults.Ok(education.ToResponse());
    }

    private static async Task<IResult> CreateLanguageAsync(
        LanguageRequest r, ProfileDbContext db, ICurrentUser currentUser, IIdGenerator ids, CancellationToken cancellationToken)
    {
        var language = new SpokenLanguage(ids.NewId(), currentUser.RequiredUserId);
        language.Update(r.Name, r.Level, r.SortOrder);
        db.Languages.Add(language);
        await db.SaveChangesAsync(cancellationToken);
        return TypedResults.Created($"/api/v1/profile/languages/{language.Id}", language.ToResponse());
    }

    private static async Task<IResult> UpdateLanguageAsync(Guid id, LanguageRequest r, ProfileDbContext db, CancellationToken cancellationToken)
    {
        var language = await db.Languages.FirstOrDefaultAsync(l => l.Id == id, cancellationToken);
        if (language is null)
        {
            return NotFound("language", id);
        }

        language.Update(r.Name, r.Level, r.SortOrder);
        await db.SaveChangesAsync(cancellationToken);
        return TypedResults.Ok(language.ToResponse());
    }

    private static async Task<IResult> DeleteAsync<T>(DbSet<T> set, Guid id, CancellationToken cancellationToken)
        where T : SharedKernel.Domain.UserOwnedEntity
    {
        var deleted = await set.Where(e => e.Id == id).ExecuteDeleteAsync(cancellationToken);
        return deleted == 0 ? NotFound(typeof(T).Name.ToLowerInvariant(), id) : TypedResults.NoContent();
    }

    private static async Task<IResult> ImportAsync(
        JsonElement document, bool? replace, CvMakerImporter importer, CancellationToken cancellationToken)
    {
        if (document.ValueKind != JsonValueKind.Object)
        {
            return Error.Validation("import_invalid", "Expected a CVMaker JSON object.").ToProblem();
        }

        return TypedResults.Ok(await importer.ImportAsync(document, replace == true, cancellationToken));
    }

    private static IResult NotFound(string entity, Guid id) =>
        Error.NotFound($"{entity}_not_found", $"The {entity} {id} was not found.").ToProblem();
}
