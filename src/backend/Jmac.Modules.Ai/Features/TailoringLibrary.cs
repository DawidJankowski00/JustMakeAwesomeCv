using System.Globalization;
using System.Text.Json;
using Jmac.Modules.Ai.Quotas;
using Jmac.SharedKernel.Contracts;

namespace Jmac.Modules.Ai.Features;

/// <summary>
/// The profile library as the model sees it: every fact gets a short ID (S1, E1, B1, P1, X1, C1), which
/// is cheaper than a GUID and makes an invented ID obvious. The IDs map back to library IDs here.
/// </summary>
internal sealed class TailoringLibrary
{
    private readonly Dictionary<string, Guid> _ids = new(StringComparer.OrdinalIgnoreCase);

    private TailoringLibrary(ProfileLibrarySnapshot library, string language)
    {
        Library = library;
        Language = language;

        var positions = library.Experiences.Select((experience, index) => new
        {
            id = Add($"E{index + 1}", experience.Id),
            role = experience.Role,
            company = experience.Company,
            period = Period(experience.Start, experience.End),
            location = experience.Location,
            summary = experience.Summary,
            tech = experience.Tech,
            bullets = experience.Bullets.Select(bullet => new { id = Add($"B{++_bullets}", bullet.Id), text = InLanguage(bullet) }).ToList(),
        }).ToList();
        var projects = library.Projects.Select((project, index) => new
        {
            id = Add($"P{index + 1}", project.Id),
            name = project.Name,
            description = language == "en" ? project.DescriptionEn ?? project.DescriptionPl : project.DescriptionPl ?? project.DescriptionEn,
            tech = project.Tech,
            elements = project.Elements.Select(element => new { id = Add($"X{++_elements}", element.Id), text = InLanguage(element) }).ToList(),
        }).ToList();

        Json = JsonSerializer.Serialize(
            new
            {
                skills = library.Skills.Select((skill, index) => new
                {
                    id = Add($"S{index + 1}", skill.SkillId),
                    name = skill.Name,
                    category = skill.Category,
                    level = skill.Level,
                    years = skill.YearsOfExperience?.ToString("0.#", CultureInfo.InvariantCulture),
                }).ToList(),
                positions,
                projects,
                certificates = library.Certifications.Select((certification, index) => new
                {
                    id = Add($"C{index + 1}", certification.Id),
                    name = certification.Name,
                    issuer = certification.Issuer,
                    date = certification.Date,
                }).ToList(),
                education = library.Educations.Select(education => new { degree = education.Degree, school = education.School, period = Period(education.Start, education.End) }).ToList(),
                languages = library.Languages.Select(spoken => new { name = spoken.Name, level = spoken.Level }).ToList(),
            },
            AiRunner.Json);
    }

    private int _bullets;
    private int _elements;

    public ProfileLibrarySnapshot Library { get; }

    public string Language { get; }

    /// <summary>The library as JSON with the short IDs (for the prompt).</summary>
    public string Json { get; }

    public static TailoringLibrary Create(ProfileLibrarySnapshot library, string language) => new(library, language);

    /// <summary>The library ID of a short ID, or null for an ID the library does not have.</summary>
    public Guid? Resolve(string? shortId) =>
        shortId is not null && _ids.TryGetValue(shortId.Trim(), out var id) ? id : null;

    /// <summary>The short ID the model knows a library fact by (for feedback), or null.</summary>
    public string? ShortId(Guid id) => _ids.FirstOrDefault(pair => pair.Value == id).Key;

    public string? InLanguage(LibraryText text) =>
        Language == "en" ? text.TextEn ?? text.TextPl : text.TextPl ?? text.TextEn;

    private static string? Period(string? start, string? end) =>
        string.IsNullOrWhiteSpace(start) && string.IsNullOrWhiteSpace(end) ? null : $"{start}–{end}";

    private string Add(string shortId, Guid id)
    {
        _ids[shortId] = id;
        return shortId;
    }
}
