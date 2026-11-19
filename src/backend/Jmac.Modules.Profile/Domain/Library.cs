using Jmac.SharedKernel.Domain;

namespace Jmac.Modules.Profile.Domain;

/// <summary>
/// The profile library: small, individually addressable facts about the user. CV tailoring selects facts
/// by ID and never invents new ones, so every bullet and project element has its own stable ID.
/// </summary>
public sealed class UserSkill : UserOwnedEntity
{
    private UserSkill()
    {
    }

    public UserSkill(Guid id, Guid userId, Guid skillId)
        : base(id, userId) => SkillId = skillId;

    public Guid SkillId { get; private set; }

    /// <summary>Self-assessed level 1–5.</summary>
    public byte? Level { get; private set; }

    public decimal? YearsOfExperience { get; private set; }

    public short? LastUsedYear { get; private set; }

    public bool IsHighlighted { get; private set; }

    public string? Note { get; private set; }

    public void Update(byte? level, decimal? years, short? lastUsedYear, bool isHighlighted, string? note)
    {
        Level = level;
        YearsOfExperience = years;
        LastUsedYear = lastUsedYear;
        IsHighlighted = isHighlighted;
        Note = Text.Clean(note);
    }
}

public sealed class Experience : UserOwnedEntity
{
    private Experience()
    {
    }

    public Experience(Guid id, Guid userId)
        : base(id, userId)
    {
    }

    public string Role { get; private set; } = string.Empty;

    public string Company { get; private set; } = string.Empty;

    public string? Location { get; private set; }

    /// <summary>Free text as in CVMaker ("2023", "03.2021").</summary>
    public string? Start { get; private set; }

    /// <summary>Free text as in CVMaker ("present", "obecnie").</summary>
    public string? End { get; private set; }

    public DateOnly? StartDate { get; private set; }

    public DateOnly? EndDate { get; private set; }

    public string? Summary { get; private set; }

    /// <summary>Technologies line ("tech" in CVMaker).</summary>
    public string? Tech { get; private set; }

    public int SortOrder { get; private set; }

    public void Update(
        string role, string company, string? location, string? start, string? end,
        DateOnly? startDate, DateOnly? endDate, string? summary, string? tech, int sortOrder)
    {
        Role = role.Trim();
        Company = company.Trim();
        Location = Text.Clean(location);
        Start = Text.Clean(start);
        End = Text.Clean(end);
        StartDate = startDate;
        EndDate = endDate;
        Summary = Text.Clean(summary);
        Tech = Text.Clean(tech);
        SortOrder = sortOrder;
    }
}

public sealed class ExperienceBullet : UserOwnedEntity, IOrderedText
{
    private ExperienceBullet()
    {
    }

    public ExperienceBullet(Guid id, Guid userId, Guid experienceId)
        : base(id, userId) => ExperienceId = experienceId;

    public Guid ExperienceId { get; private set; }

    public string? TextPl { get; private set; }

    public string? TextEn { get; private set; }

    public int SortOrder { get; private set; }

    public void Update(string? textPl, string? textEn, int sortOrder)
    {
        TextPl = Text.Clean(textPl);
        TextEn = Text.Clean(textEn);
        SortOrder = sortOrder;
    }
}

public sealed class Project : UserOwnedEntity
{
    private Project()
    {
    }

    public Project(Guid id, Guid userId)
        : base(id, userId)
    {
    }

    public string Name { get; private set; } = string.Empty;

    public string? Link { get; private set; }

    public string? DescriptionPl { get; private set; }

    public string? DescriptionEn { get; private set; }

    public string? Tech { get; private set; }

    public bool IsPublic { get; private set; }

    public int SortOrder { get; private set; }

    public void Update(string name, string? link, string? descriptionPl, string? descriptionEn, string? tech, bool isPublic, int sortOrder)
    {
        Name = name.Trim();
        Link = Text.Clean(link);
        DescriptionPl = Text.Clean(descriptionPl);
        DescriptionEn = Text.Clean(descriptionEn);
        Tech = Text.Clean(tech);
        IsPublic = isPublic;
        SortOrder = sortOrder;
    }
}

public enum ProjectElementKind : byte
{
    Feature = 0,
    Architecture = 1,
    Quality = 2,
    Deployment = 3,
    Result = 4,
}

public sealed class ProjectElement : UserOwnedEntity, IOrderedText
{
    private ProjectElement()
    {
    }

    public ProjectElement(Guid id, Guid userId, Guid projectId)
        : base(id, userId) => ProjectId = projectId;

    public Guid ProjectId { get; private set; }

    public string? TextPl { get; private set; }

    public string? TextEn { get; private set; }

    public ProjectElementKind Kind { get; private set; }

    public int SortOrder { get; private set; }

    public void Update(string? textPl, string? textEn, int sortOrder) => Update(textPl, textEn, Kind, sortOrder);

    public void Update(string? textPl, string? textEn, ProjectElementKind kind, int sortOrder)
    {
        TextPl = Text.Clean(textPl);
        TextEn = Text.Clean(textEn);
        Kind = kind;
        SortOrder = sortOrder;
    }
}

public sealed class Certification : UserOwnedEntity
{
    private Certification()
    {
    }

    public Certification(Guid id, Guid userId)
        : base(id, userId)
    {
    }

    public string Name { get; private set; } = string.Empty;

    public string? Issuer { get; private set; }

    /// <summary>Free text as in CVMaker ("2024", "05.2024").</summary>
    public string? Date { get; private set; }

    public string? CredentialUrl { get; private set; }

    public DateOnly? ExpiresAt { get; private set; }

    public int SortOrder { get; private set; }

    public void Update(string name, string? issuer, string? date, string? credentialUrl, DateOnly? expiresAt, int sortOrder)
    {
        Name = name.Trim();
        Issuer = Text.Clean(issuer);
        Date = Text.Clean(date);
        CredentialUrl = Text.Clean(credentialUrl);
        ExpiresAt = expiresAt;
        SortOrder = sortOrder;
    }
}

public sealed class Education : UserOwnedEntity
{
    private Education()
    {
    }

    public Education(Guid id, Guid userId)
        : base(id, userId)
    {
    }

    public string Degree { get; private set; } = string.Empty;

    public string? School { get; private set; }

    public string? Start { get; private set; }

    public string? End { get; private set; }

    public string? Location { get; private set; }

    public string? Description { get; private set; }

    public int SortOrder { get; private set; }

    public void Update(string degree, string? school, string? start, string? end, string? location, string? description, int sortOrder)
    {
        Degree = degree.Trim();
        School = Text.Clean(school);
        Start = Text.Clean(start);
        End = Text.Clean(end);
        Location = Text.Clean(location);
        Description = Text.Clean(description);
        SortOrder = sortOrder;
    }
}

public sealed class SpokenLanguage : UserOwnedEntity
{
    private SpokenLanguage()
    {
    }

    public SpokenLanguage(Guid id, Guid userId)
        : base(id, userId)
    {
    }

    public string Name { get; private set; } = string.Empty;

    /// <summary>CVMaker levels: Native, Fluent, Advanced, Intermediate, Basic (or empty).</summary>
    public string? Level { get; private set; }

    public int SortOrder { get; private set; }

    public void Update(string name, string? level, int sortOrder)
    {
        Name = name.Trim();
        Level = Text.Clean(level);
        SortOrder = sortOrder;
    }
}

/// <summary>Child rows with bilingual text and an order (experience bullets, project elements).</summary>
public interface IOrderedText
{
    Guid Id { get; }

    void Update(string? textPl, string? textEn, int sortOrder);
}

internal static class Text
{
    public static string? Clean(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}
