using System.Net;
using Jmac.Desktop.Core.Profile;
using Jmac.Desktop.Core.Users;
using Refit;

namespace Jmac.Desktop.Infrastructure.Api;

public sealed record EditSkillDto(CatalogSkill Skill, byte? Level, decimal? YearsOfExperience, short? LastUsedYear, bool IsHighlighted, string? Note)
{
    public EditableSkill ToSkill() => new(Skill, Level, YearsOfExperience, LastUsedYear, IsHighlighted, Note);
}

public sealed record ReplaceSkillsDto(IReadOnlyList<SkillChange> Skills);

/// <summary>A bullet (the API has no kind there) or a project element.</summary>
public sealed record EntryItemDto(Guid? Id, string? TextPl, string? TextEn, ElementKind? Kind = null)
{
    public EntryItem ToItem() => new(Id, TextPl, TextEn, Kind ?? ElementKind.Feature);
}

public sealed record ExperienceDto(
    Guid? Id, string Role, string Company, string? Location, string? Start, string? End, string? StartDate, string? EndDate,
    string? Summary, string? Tech, int SortOrder, IReadOnlyList<EntryItemDto> Bullets);

public sealed record ProjectDto(
    Guid? Id, string Name, string? Link, string? DescriptionPl, string? DescriptionEn, string? Tech, bool IsPublic, int SortOrder,
    IReadOnlyList<EntryItemDto> Elements);

public sealed record CertificationDto(Guid? Id, string Name, string? Issuer, string? Date, string? CredentialUrl, string? ExpiresAt, int SortOrder);

public sealed record EducationDto(
    Guid? Id, string Degree, string? School, string? Start, string? End, string? Location, string? Description, int SortOrder);

public sealed record LanguageDto(Guid? Id, string Name, string? Level, int SortOrder);

/// <summary>The API's <c>GET /profile</c> answer with everything that is edited.</summary>
public sealed record EditProfileDto(
    IReadOnlyList<EditSkillDto> Skills,
    IReadOnlyList<ExperienceDto> Experiences,
    IReadOnlyList<ProjectDto> Projects,
    IReadOnlyList<CertificationDto> Certifications,
    IReadOnlyList<EducationDto> Educations,
    IReadOnlyList<LanguageDto> Languages);

/// <summary>The API's profile endpoints that change the library.</summary>
public interface IProfileEditApi
{
    [Get("/api/v1/profile")]
    Task<EditProfileDto> GetAsync(CancellationToken cancellationToken);

    [Get("/api/v1/skills/search")]
    Task<List<CatalogSkill>> SearchSkillsAsync(string q, int limit, CancellationToken cancellationToken);

    [Put("/api/v1/profile/skills")]
    Task<List<EditSkillDto>> ReplaceSkillsAsync([Body] ReplaceSkillsDto request, CancellationToken cancellationToken);

    [Post("/api/v1/profile/experiences")]
    Task<ExperienceDto> CreateExperienceAsync([Body] ExperienceDto request, CancellationToken cancellationToken);

    [Put("/api/v1/profile/experiences/{id}")]
    Task<ExperienceDto> UpdateExperienceAsync(Guid id, [Body] ExperienceDto request, CancellationToken cancellationToken);

    [Post("/api/v1/profile/projects")]
    Task<ProjectDto> CreateProjectAsync([Body] ProjectDto request, CancellationToken cancellationToken);

    [Put("/api/v1/profile/projects/{id}")]
    Task<ProjectDto> UpdateProjectAsync(Guid id, [Body] ProjectDto request, CancellationToken cancellationToken);

    [Post("/api/v1/profile/certifications")]
    Task<CertificationDto> CreateCertificationAsync([Body] CertificationDto request, CancellationToken cancellationToken);

    [Put("/api/v1/profile/certifications/{id}")]
    Task<CertificationDto> UpdateCertificationAsync(Guid id, [Body] CertificationDto request, CancellationToken cancellationToken);

    [Post("/api/v1/profile/educations")]
    Task<EducationDto> CreateEducationAsync([Body] EducationDto request, CancellationToken cancellationToken);

    [Put("/api/v1/profile/educations/{id}")]
    Task<EducationDto> UpdateEducationAsync(Guid id, [Body] EducationDto request, CancellationToken cancellationToken);

    [Post("/api/v1/profile/languages")]
    Task<LanguageDto> CreateLanguageAsync([Body] LanguageDto request, CancellationToken cancellationToken);

    [Put("/api/v1/profile/languages/{id}")]
    Task<LanguageDto> UpdateLanguageAsync(Guid id, [Body] LanguageDto request, CancellationToken cancellationToken);

    [Delete("/api/v1/profile/{kind}/{id}")]
    Task DeleteAsync(string kind, Guid id, CancellationToken cancellationToken);
}

/// <summary>The profile library through the API: every kind of entry as one shape, with its fields by the API's names.</summary>
internal sealed class ProfileEditClient(IProfileEditApi api) : IProfileEditClient
{
    private const int SearchLimit = 8;

    public Task<EditableProfile> GetAsync(CancellationToken cancellationToken) =>
        FilesClient.CallAsync(
            async () =>
            {
                var profile = await api.GetAsync(cancellationToken);
                return new EditableProfile(
                    [.. profile.Skills.Select(skill => skill.ToSkill())],
                    [
                        .. profile.Certifications.Select(Entry),
                        .. profile.Educations.Select(Entry),
                        .. profile.Languages.Select(Entry),
                        .. profile.Projects.Select(Entry),
                        .. profile.Experiences.Select(Entry),
                    ]);
            },
            cancellationToken);

    public async Task<IReadOnlyList<CatalogSkill>> SearchSkillsAsync(string query, CancellationToken cancellationToken) =>
        await FilesClient.CallAsync(() => api.SearchSkillsAsync(query, SearchLimit, cancellationToken), cancellationToken);

    public Task<IReadOnlyList<EditableSkill>> ReplaceSkillsAsync(IReadOnlyList<SkillChange> skills, CancellationToken cancellationToken) =>
        FilesClient.CallAsync<IReadOnlyList<EditableSkill>>(
            async () => [.. (await api.ReplaceSkillsAsync(new ReplaceSkillsDto(skills), cancellationToken)).Select(skill => skill.ToSkill())],
            cancellationToken);

    public Task<ProfileEntry> SaveAsync(ProfileEntry entry, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(entry);
        return CallAsync(
            async () => entry.Kind switch
            {
                EntryKind.Certifications => Entry(await SendAsync(entry, Certification(entry), api.CreateCertificationAsync, api.UpdateCertificationAsync, cancellationToken)),
                EntryKind.Educations => Entry(await SendAsync(entry, Education(entry), api.CreateEducationAsync, api.UpdateEducationAsync, cancellationToken)),
                EntryKind.Languages => Entry(await SendAsync(entry, Language(entry), api.CreateLanguageAsync, api.UpdateLanguageAsync, cancellationToken)),
                EntryKind.Projects => Entry(await SendAsync(entry, Project(entry), api.CreateProjectAsync, api.UpdateProjectAsync, cancellationToken)),
                _ => Entry(await SendAsync(entry, Experience(entry), api.CreateExperienceAsync, api.UpdateExperienceAsync, cancellationToken)),
            },
            cancellationToken);
    }

    public Task DeleteAsync(EntryKind kind, Guid id, CancellationToken cancellationToken) =>
        CallAsync(
            async () =>
            {
                await api.DeleteAsync(kind.ToString().ToLowerInvariant(), id, cancellationToken);
                return true;
            },
            cancellationToken);

    private static Task<T> SendAsync<T>(
        ProfileEntry entry, T request, Func<T, CancellationToken, Task<T>> create, Func<Guid, T, CancellationToken, Task<T>> update, CancellationToken cancellationToken) =>
        entry.Id is { } id ? update(id, request, cancellationToken) : create(request, cancellationToken);

    /// <summary>Like the other clients, and an entry that is not there (404) as its own case.</summary>
    private static async Task<T> CallAsync<T>(Func<Task<T>> call, CancellationToken cancellationToken)
    {
        try
        {
            return await FilesClient.CallAsync(call, cancellationToken);
        }
        catch (ApiRejectedException refused) when (refused.InnerException is ApiException { StatusCode: HttpStatusCode.NotFound })
        {
            throw new ProfileEntryGoneException();
        }
    }

    private static CertificationDto Certification(ProfileEntry e) =>
        new(e.Id, e.Field("name") ?? string.Empty, e.Field("issuer"), e.Field("date"), e.Field("credentialUrl"), e.Field("expiresAt"), e.SortOrder);

    private static EducationDto Education(ProfileEntry e) =>
        new(e.Id, e.Field("degree") ?? string.Empty, e.Field("school"), e.Field("start"), e.Field("end"), e.Field("location"), e.Field("description"), e.SortOrder);

    private static LanguageDto Language(ProfileEntry e) => new(e.Id, e.Field("name") ?? string.Empty, e.Field("level"), e.SortOrder);

    private static ProjectDto Project(ProfileEntry e) =>
        new(e.Id, e.Field("name") ?? string.Empty, e.Field("link"), e.Field("descriptionPl"), e.Field("descriptionEn"), e.Field("tech"), e.IsPublic, e.SortOrder,
            [.. e.Items.Select(item => new EntryItemDto(item.Id, item.TextPl, item.TextEn, item.Kind))]);

    private static ExperienceDto Experience(ProfileEntry e) =>
        new(e.Id, e.Field("role") ?? string.Empty, e.Field("company") ?? string.Empty, e.Field("location"), e.Field("start"), e.Field("end"),
            e.Field(ProfileForms.StartDate), e.Field(ProfileForms.EndDate), e.Field("summary"), e.Field("tech"), e.SortOrder,
            [.. e.Items.Select(item => new EntryItemDto(item.Id, item.TextPl, item.TextEn))]);

    private static ProfileEntry Entry(CertificationDto c) => Entry(
        EntryKind.Certifications, c.Id, c.SortOrder, ("name", c.Name), ("issuer", c.Issuer), ("date", c.Date), ("credentialUrl", c.CredentialUrl), ("expiresAt", c.ExpiresAt));

    private static ProfileEntry Entry(EducationDto e) => Entry(
        EntryKind.Educations, e.Id, e.SortOrder, ("degree", e.Degree), ("school", e.School), ("start", e.Start), ("end", e.End), ("location", e.Location), ("description", e.Description));

    private static ProfileEntry Entry(LanguageDto l) => Entry(EntryKind.Languages, l.Id, l.SortOrder, ("name", l.Name), ("level", l.Level));

    private static ProfileEntry Entry(ProjectDto p) =>
        Entry(
            EntryKind.Projects, p.Id, p.SortOrder, ("name", p.Name), ("link", p.Link), ("descriptionPl", p.DescriptionPl), ("descriptionEn", p.DescriptionEn), ("tech", p.Tech))
        with
        { IsPublic = p.IsPublic, Items = [.. p.Elements.Select(item => item.ToItem())] };

    private static ProfileEntry Entry(ExperienceDto e) =>
        Entry(
            EntryKind.Experiences, e.Id, e.SortOrder, ("role", e.Role), ("company", e.Company), ("location", e.Location), ("start", e.Start), ("end", e.End),
            (ProfileForms.StartDate, e.StartDate), (ProfileForms.EndDate, e.EndDate), ("summary", e.Summary), ("tech", e.Tech))
        with
        { Items = [.. e.Bullets.Select(item => item.ToItem())] };

    private static ProfileEntry Entry(EntryKind kind, Guid? id, int sortOrder, params (string Name, string? Value)[] fields) => new(
        kind,
        id,
        sortOrder,
        fields.Where(field => !string.IsNullOrEmpty(field.Value)).ToDictionary(field => field.Name, field => field.Value!, StringComparer.Ordinal),
        IsPublic: false,
        Items: []);
}
