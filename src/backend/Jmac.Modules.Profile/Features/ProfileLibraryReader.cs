using Jmac.SharedKernel.Contracts;

namespace Jmac.Modules.Profile.Features;

/// <summary>Exposes the user's library to the AI module, in CV order.</summary>
internal sealed class ProfileLibraryReader(ProfileLibrary library) : IProfileLibraryReader
{
    public async Task<ProfileLibrarySnapshot> LoadAsync(CancellationToken cancellationToken)
    {
        var profile = await library.LoadAsync(cancellationToken);
        return new ProfileLibrarySnapshot(
            profile.Skills.Select(s => new LibrarySkill(s.Skill.Id, s.Skill.Name, s.Skill.Category, s.Level, s.YearsOfExperience, s.IsHighlighted)).ToList(),
            profile.Experiences.Select(e => new LibraryExperience(
                e.Id, e.Role, e.Company, e.Location, e.Start, e.End, e.Summary, e.Tech,
                e.Bullets.OrderBy(b => b.SortOrder).Select(b => new LibraryText(b.Id, b.TextPl, b.TextEn)).ToList())).ToList(),
            profile.Projects.Select(p => new LibraryProject(
                p.Id, p.Name, p.Link, p.DescriptionPl, p.DescriptionEn, p.Tech, p.IsPublic,
                p.Elements.OrderBy(el => el.SortOrder).Select(el => new LibraryText(el.Id, el.TextPl, el.TextEn)).ToList())).ToList(),
            profile.Certifications.Select(c => new LibraryCertification(c.Id, c.Name, c.Issuer, c.Date)).ToList(),
            profile.Educations.Select(e => new LibraryEducation(e.Id, e.Degree, e.School, e.Start, e.End, e.Location, e.Description)).ToList(),
            profile.Languages.Select(l => new LibraryLanguage(l.Id, l.Name, l.Level)).ToList());
    }
}
