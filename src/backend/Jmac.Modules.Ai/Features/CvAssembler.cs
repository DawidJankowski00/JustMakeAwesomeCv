using System.Text.Json.Nodes;
using Jmac.SharedKernel.Contracts;

namespace Jmac.Modules.Ai.Features;

/// <summary>
/// Builds the tailored CV in the CVMaker JSON schema: the base CV keeps everything the library does not
/// hold (settings and template, personal data and photo, interests, the consent clause); the chosen facts
/// replace the summary, experience, projects, certificates and skills. Without a base CV, education and
/// languages come from the library.
/// </summary>
internal static class CvAssembler
{
    public static JsonObject Assemble(CvForAi? baseCv, TailoringLibrary library, TailoringSelection selection)
    {
        ArgumentNullException.ThrowIfNull(library);
        ArgumentNullException.ThrowIfNull(selection);
        var facts = library.Library;
        var root = baseCv is not null && JsonNode.Parse(baseCv.ContentJson) is JsonObject parsed ? parsed : Empty(facts);

        var settings = root["settings"] as JsonObject ?? new JsonObject();
        settings["lang"] = library.Language;
        root["settings"] = settings;

        if (selection.Title is not null)
        {
            var personal = root["personal"] as JsonObject ?? new JsonObject();
            personal["title"] = selection.Title;
            root["personal"] = personal;
        }

        if (selection.Summary is not null)
        {
            root["summary"] = selection.Summary;
        }

        root["experience"] = new JsonArray(selection.Experiences.Select(chosen =>
        {
            var experience = facts.Experiences.Single(e => e.Id == chosen.ExperienceId);
            var bullets = chosen.BulletIds.Select(id => library.InLanguage(experience.Bullets.Single(b => b.Id == id)));
            return (JsonNode)new JsonObject
            {
                ["role"] = experience.Role,
                ["company"] = experience.Company,
                ["start"] = experience.Start ?? string.Empty,
                ["end"] = experience.End ?? string.Empty,
                ["location"] = experience.Location ?? string.Empty,
                ["description"] = Description(experience.Summary, bullets),
                ["tech"] = experience.Tech ?? string.Empty,
            };
        }).ToArray());

        root["projects"] = new JsonArray(selection.Projects.Select(chosen =>
        {
            var project = facts.Projects.Single(p => p.Id == chosen.ProjectId);
            var description = library.Language == "en" ? project.DescriptionEn ?? project.DescriptionPl : project.DescriptionPl ?? project.DescriptionEn;
            var elements = chosen.ElementIds.Select(id => library.InLanguage(project.Elements.Single(e => e.Id == id)));
            return (JsonNode)new JsonObject
            {
                ["name"] = project.Name,
                ["link"] = project.IsPublic ? project.Link ?? string.Empty : string.Empty,
                ["description"] = Description(description, elements),
                ["tech"] = project.Tech ?? string.Empty,
            };
        }).ToArray());

        root["certifications"] = new JsonArray(selection.CertificationIds.Select(id =>
        {
            var certification = facts.Certifications.Single(c => c.Id == id);
            return (JsonNode)new JsonObject
            {
                ["name"] = certification.Name,
                ["issuer"] = certification.Issuer ?? string.Empty,
                ["date"] = certification.Date ?? string.Empty,
            };
        }).ToArray());

        // CVMaker's grouped skills: one "Category: a, b" line per group.
        var skillNames = facts.Skills.ToDictionary(s => s.SkillId, s => s.Name);
        root["skills"] = string.Join('\n', selection.SkillGroups.Select(group =>
            $"{group.Category}: {string.Join(", ", group.SkillIds.Select(id => skillNames[id]))}"));

        return root;
    }

    /// <summary>The CVMaker description: a summary line, then one "- " line per chosen bullet or element.</summary>
    private static string Description(string? summary, IEnumerable<string?> lines)
    {
        var parts = new List<string>();
        if (!string.IsNullOrWhiteSpace(summary))
        {
            parts.Add(summary.Trim());
        }

        parts.AddRange(lines.Where(line => !string.IsNullOrWhiteSpace(line)).Select(line => $"- {line!.Trim()}"));
        return string.Join('\n', parts);
    }

    private static JsonObject Empty(ProfileLibrarySnapshot facts) => new()
    {
        ["settings"] = new JsonObject { ["template"] = "awesome" },
        ["personal"] = new JsonObject(),
        ["summary"] = string.Empty,
        ["education"] = new JsonArray(facts.Educations.Select(education => (JsonNode)new JsonObject
        {
            ["degree"] = education.Degree,
            ["school"] = education.School ?? string.Empty,
            ["start"] = education.Start ?? string.Empty,
            ["end"] = education.End ?? string.Empty,
            ["location"] = education.Location ?? string.Empty,
            ["description"] = education.Description ?? string.Empty,
        }).ToArray()),
        ["languages"] = new JsonArray(facts.Languages.Select(spoken => (JsonNode)new JsonObject
        {
            ["name"] = spoken.Name,
            ["level"] = spoken.Level ?? string.Empty,
        }).ToArray()),
    };
}
