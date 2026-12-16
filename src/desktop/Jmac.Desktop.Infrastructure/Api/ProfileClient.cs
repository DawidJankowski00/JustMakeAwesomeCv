using Jmac.Desktop.Core.Profile;
using Refit;

namespace Jmac.Desktop.Infrastructure.Api;

public sealed record SkillDto(Guid Id, string Name, string Category);

public sealed record UserSkillDto(SkillDto Skill, byte? Level, decimal? YearsOfExperience, short? LastUsedYear, bool IsHighlighted, string? Note);

/// <summary>The API's <c>GET /profile</c> answer (the fields the app uses).</summary>
public sealed record ProfileDto(
    IReadOnlyList<UserSkillDto> Skills,
    IReadOnlyList<ProfileExperience> Experiences,
    IReadOnlyList<ProfileProject> Projects,
    IReadOnlyList<ProfileCertification> Certifications,
    IReadOnlyList<ProfileEducation> Educations,
    IReadOnlyList<ProfileLanguage> Languages)
{
    public ProfileLibrary ToLibrary() => new(
        [.. Skills.Select(s => new ProfileSkill(s.Skill.Id, s.Skill.Name, s.Skill.Category, s.Level, s.YearsOfExperience, s.LastUsedYear, s.IsHighlighted, s.Note))],
        Experiences,
        Projects,
        Certifications,
        Educations,
        Languages);
}

/// <summary>The API's profile library.</summary>
public interface IProfileApi
{
    [Get("/api/v1/profile")]
    Task<ProfileDto> GetProfileAsync(CancellationToken cancellationToken);
}

internal sealed class ProfileClient(IProfileApi api) : IProfileClient
{
    public async Task<ProfileLibrary> GetProfileAsync(CancellationToken cancellationToken) =>
        (await FilesClient.CallAsync(() => api.GetProfileAsync(cancellationToken), cancellationToken)).ToLibrary();
}
