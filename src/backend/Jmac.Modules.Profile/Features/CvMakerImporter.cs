using System.Text.Json;
using Jmac.Modules.Profile.Domain;
using Jmac.Modules.Profile.Persistence;
using Jmac.SharedKernel;
using Jmac.SharedKernel.Users;
using Microsoft.EntityFrameworkCore;

namespace Jmac.Modules.Profile.Features;

/// <summary>
/// Splits a CVMaker document into the profile library: description lines starting with "- " (or "• ")
/// become separate bullets / project elements, other lines become the summary or description; the
/// "Category: a, b" skill lines and the "tech" fields become user skills resolved against the catalogue.
/// Text goes into the language of the document (<c>settings.lang</c>).
/// </summary>
public sealed class CvMakerImporter(ProfileDbContext db, ProfileLibrary library, ICurrentUser currentUser, IIdGenerator ids)
{
    private static readonly char[] SkillSeparators = [',', ';', '|'];

    /// <summary>
    /// Imports the document in one transaction: with <paramref name="replace"/> the existing library is
    /// removed only when the whole import succeeds.
    /// </summary>
    public async Task<ImportResult> ImportAsync(JsonElement document, bool replace, CancellationToken cancellationToken)
    {
        var strategy = db.Database.CreateExecutionStrategy();
        return await strategy.ExecuteAsync(async () =>
        {
            db.ChangeTracker.Clear();
            await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
            var result = await ImportCoreAsync(document, replace, cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            return result;
        });
    }

    private async Task<ImportResult> ImportCoreAsync(JsonElement document, bool replace, CancellationToken cancellationToken)
    {
        var userId = currentUser.RequiredUserId;
        var polish = !string.Equals(GetString(Get(document, "settings"), "lang"), "en", StringComparison.OrdinalIgnoreCase);

        if (replace)
        {
            await ClearAsync(cancellationToken);
        }

        var offset = replace ? 0 : await db.Experiences.CountAsync(cancellationToken);
        int experiences = 0, bullets = 0, projects = 0, elements = 0;
        var techNames = new List<(string Name, string? Category)>();

        foreach (var item in Array(document, "experience"))
        {
            var role = GetString(item, "role");
            var company = GetString(item, "company");
            if (role is null && company is null)
            {
                continue;
            }

            var (summary, lines) = SplitDescription(GetString(item, "description"));
            var experience = new Experience(ids.NewId(), userId);
            experience.Update(Fit(role, 200) ?? "—", Fit(company, 300) ?? "—", Fit(GetString(item, "location"), 400),
                Fit(GetString(item, "start"), 40), Fit(GetString(item, "end"), 40),
                null, null, Fit(summary, 2000), Fit(GetString(item, "tech"), 1000), offset + experiences++);
            db.Experiences.Add(experience);

            for (var i = 0; i < lines.Count; i++)
            {
                var bullet = new ExperienceBullet(ids.NewId(), userId, experience.Id);
                var text = Fit(lines[i], 1000);
                bullet.Update(polish ? text : null, polish ? null : text, i);
                db.ExperienceBullets.Add(bullet);
                bullets++;
            }

            techNames.AddRange(SplitList(GetString(item, "tech")).Select(name => (name, (string?)null)));
        }

        var projectOffset = replace ? 0 : await db.Projects.CountAsync(cancellationToken);
        foreach (var item in Array(document, "projects"))
        {
            var name = GetString(item, "name");
            if (name is null)
            {
                continue;
            }

            var (description, lines) = SplitDescription(GetString(item, "description"));
            var project = new Project(ids.NewId(), userId);
            description = Fit(description, 2000);
            project.Update(Fit(name, 200)!, Fit(GetString(item, "link"), 500), polish ? description : null, polish ? null : description,
                Fit(GetString(item, "tech"), 1000), isPublic: true, projectOffset + projects++);
            db.Projects.Add(project);

            for (var i = 0; i < lines.Count; i++)
            {
                var element = new ProjectElement(ids.NewId(), userId, project.Id);
                var text = Fit(lines[i], 1000);
                element.Update(polish ? text : null, polish ? null : text, ProjectElementKind.Feature, i);
                db.ProjectElements.Add(element);
                elements++;
            }

            techNames.AddRange(SplitList(GetString(item, "tech")).Select(n => (n, (string?)null)));
        }

        var certifications = AddSimple(document, "certifications", "name", (item, name, index) =>
        {
            var certification = new Certification(ids.NewId(), userId);
            certification.Update(Fit(name, 300)!, Fit(GetString(item, "issuer"), 200), Fit(GetString(item, "date"), 40), null, null, index);
            db.Certifications.Add(certification);
        });

        var educations = AddSimple(document, "education", "degree", (item, degree, index) =>
        {
            var education = new Education(ids.NewId(), userId);
            education.Update(Fit(degree, 300)!, Fit(GetString(item, "school"), 300), Fit(GetString(item, "start"), 40),
                Fit(GetString(item, "end"), 40), Fit(GetString(item, "location"), 400), Fit(GetString(item, "description"), 2000), index);
            db.Educations.Add(education);
        });

        var languages = AddSimple(document, "languages", "name", (item, name, index) =>
        {
            var language = new SpokenLanguage(ids.NewId(), userId);
            language.Update(Fit(name, 100)!, Fit(GetString(item, "level"), 40), index);
            db.Languages.Add(language);
        });

        techNames.InsertRange(0, ParseSkillLines(GetString(document, "skills")));
        var (skills, newCatalogSkills) = await AddSkillsAsync(userId, techNames, cancellationToken);

        await db.SaveChangesAsync(cancellationToken);
        return new ImportResult(experiences, bullets, projects, elements, certifications, educations, languages, skills, newCatalogSkills);
    }

    private async Task<(int Added, int NewCatalog)> AddSkillsAsync(
        Guid userId, List<(string Name, string? Category)> names, CancellationToken cancellationToken)
    {
        var owned = (await db.UserSkills.Select(s => s.SkillId).ToListAsync(cancellationToken)).ToHashSet();
        int added = 0, created = 0;

        foreach (var (name, category) in names.Where(n => n.Name.Length is > 0 and <= 100))
        {
            var (skill, isNew) = await library.ResolveAsync(name, category, cancellationToken);
            created += isNew ? 1 : 0;
            if (owned.Add(skill.Id))
            {
                db.UserSkills.Add(new UserSkill(ids.NewId(), userId, skill.Id));
                added++;
            }
        }

        return (added, created);
    }

    private async Task ClearAsync(CancellationToken cancellationToken)
    {
        await db.ExperienceBullets.ExecuteDeleteAsync(cancellationToken);
        await db.Experiences.ExecuteDeleteAsync(cancellationToken);
        await db.ProjectElements.ExecuteDeleteAsync(cancellationToken);
        await db.Projects.ExecuteDeleteAsync(cancellationToken);
        await db.Certifications.ExecuteDeleteAsync(cancellationToken);
        await db.Educations.ExecuteDeleteAsync(cancellationToken);
        await db.Languages.ExecuteDeleteAsync(cancellationToken);
        await db.UserSkills.ExecuteDeleteAsync(cancellationToken);
    }

    /// <summary>Parses CVMaker skill lines ("Category: a, b, c"); the category is a hint for new catalogue entries.</summary>
    internal static IEnumerable<(string Name, string? Category)> ParseSkillLines(string? skills)
    {
        foreach (var line in (skills ?? string.Empty).Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var colon = line.IndexOf(':', StringComparison.Ordinal);
            var category = colon > 0 ? line[..colon].Trim() : null;
            var list = colon > 0 ? line[(colon + 1)..] : line;
            foreach (var name in SplitList(list))
            {
                yield return (name, category is null ? null : Skill.ToSlug(category));
            }
        }
    }

    /// <summary>Separates "- " bullet lines from the remaining prose.</summary>
    internal static (string? Prose, List<string> Bullets) SplitDescription(string? description)
    {
        var prose = new List<string>();
        var bullets = new List<string>();
        foreach (var raw in (description ?? string.Empty).Split('\n'))
        {
            var line = raw.Trim();
            if (line.Length == 0)
            {
                continue;
            }

            if (line.StartsWith("- ", StringComparison.Ordinal) || line.StartsWith("• ", StringComparison.Ordinal) || line.StartsWith("* ", StringComparison.Ordinal))
            {
                bullets.Add(line[2..].Trim());
            }
            else
            {
                prose.Add(line);
            }
        }

        return (prose.Count == 0 ? null : string.Join('\n', prose), bullets);
    }

    /// <summary>Trims imported text to the column length (CVMaker has no limits).</summary>
    private static string? Fit(string? value, int maxLength) =>
        value is null || value.Length <= maxLength ? value : value[..maxLength].TrimEnd();

    private static string[] SplitList(string? value) =>
        (value ?? string.Empty).Split(SkillSeparators, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    private static int AddSimple(JsonElement document, string property, string required, Action<JsonElement, string, int> add)
    {
        var count = 0;
        foreach (var item in Array(document, property))
        {
            if (GetString(item, required) is { } value)
            {
                add(item, value, count++);
            }
        }

        return count;
    }

    private static IEnumerable<JsonElement> Array(JsonElement document, string property) =>
        document.TryGetProperty(property, out var value) && value.ValueKind == JsonValueKind.Array
            ? value.EnumerateArray().Where(item => item.ValueKind == JsonValueKind.Object)
            : [];

    private static JsonElement Get(JsonElement element, string property) =>
        element.ValueKind == JsonValueKind.Object && element.TryGetProperty(property, out var value) ? value : default;

    private static string? GetString(JsonElement element, string property) =>
        element.ValueKind == JsonValueKind.Object
        && element.TryGetProperty(property, out var value)
        && value.ValueKind == JsonValueKind.String
        && !string.IsNullOrWhiteSpace(value.GetString())
            ? value.GetString()!.Trim()
            : null;
}
