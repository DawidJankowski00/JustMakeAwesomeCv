using System.Text.Json;

namespace Jmac.Modules.Profile.Domain;

/// <summary>
/// Seed data for the skill catalogue, generated from the CVMaker stack presets
/// (<c>Seed/skills.json</c>) plus curated aliases.
/// </summary>
public static class SkillCatalogSeed
{
    private static readonly Dictionary<string, string> CuratedAliases = new(StringComparer.Ordinal)
    {
        ["js"] = "javascript",
        ["ecmascript"] = "javascript",
        ["ts"] = "typescript",
        ["node"] = "nodejs",
        ["node js"] = "nodejs",
        ["postgres"] = "postgresql",
        ["psql"] = "postgresql",
        ["mssql"] = "ms-sql-server",
        ["sql server"] = "ms-sql-server",
        ["microsoft sql server"] = "ms-sql-server",
        ["t-sql"] = "ms-sql-server",
        ["k8s"] = "kubernetes",
        ["golang"] = "go",
        ["py"] = "python",
        ["python3"] = "python",
        ["ef core"] = "entity-framework-core",
        ["efcore"] = "entity-framework-core",
        ["entity framework"] = "entity-framework-core",
        ["asp.net"] = "aspnet-core",
        ["asp.net core web api"] = "aspnet-core",
        ["reactjs"] = "react",
        ["react js"] = "react",
        ["vue"] = "vuejs",
        ["vue js"] = "vuejs",
        ["vue 3"] = "vue-3",
        ["next"] = "nextjs",
        ["next js"] = "nextjs",
        ["kafka"] = "apache-kafka",
        ["spark"] = "apache-spark",
        ["pyspark"] = "apache-spark",
        ["rabbit"] = "rabbitmq",
        ["gh actions"] = "github-actions",
        ["c sharp"] = "csharp",
        ["dotnet"] = "csharp",
        ["c++"] = "cpp17-20",
        ["cpp"] = "cpp17-20",
        ["sklearn"] = "scikit-learn",
        ["tf"] = "terraform",
        ["html"] = "html5",
        ["css"] = "css3",
        ["mongo"] = "mongodb",
        ["jetpack"] = "jetpack-compose",
    };

    private static readonly Lazy<(IReadOnlyList<Skill> Skills, IReadOnlyList<SkillAlias> Aliases)> Data = new(Load);

    public static IReadOnlyList<Skill> Skills => Data.Value.Skills;

    public static IReadOnlyList<SkillAlias> Aliases => Data.Value.Aliases;

    private static (IReadOnlyList<Skill>, IReadOnlyList<SkillAlias>) Load()
    {
        using var stream = typeof(SkillCatalogSeed).Assembly.GetManifestResourceStream("Jmac.Modules.Profile.Seed.skills.json")
            ?? throw new InvalidOperationException("Skill seed resource is missing.");
        using var document = JsonDocument.Parse(stream);

        var skills = document.RootElement.GetProperty("skills").EnumerateArray()
            .Select(item => new Skill(
                Skill.SeedId(item.GetProperty("slug").GetString()!),
                item.GetProperty("slug").GetString()!,
                item.GetProperty("name").GetString()!,
                item.GetProperty("category").GetString()!,
                isApproved: true,
                createdByUserId: null))
            .ToList();

        var bySlug = skills.ToDictionary(s => s.Slug, StringComparer.Ordinal);
        var aliases = new Dictionary<string, SkillAlias>(StringComparer.Ordinal);

        void Add(string alias, Skill skill)
        {
            var entry = new SkillAlias(alias, skill.Id);
            aliases.TryAdd(entry.Alias, entry);
        }

        foreach (var skill in skills)
        {
            Add(skill.Name, skill);
            Add(skill.Slug, skill);
        }

        foreach (var (alias, slug) in CuratedAliases)
        {
            if (bySlug.TryGetValue(slug, out var skill))
            {
                Add(alias, skill);
            }
        }

        return (skills, aliases.Values.OrderBy(a => a.Alias, StringComparer.Ordinal).ToList());
    }
}
