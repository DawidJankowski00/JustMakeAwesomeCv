using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using Jmac.SharedKernel;

namespace Jmac.Modules.Profile.Domain;

/// <summary>
/// Global technology catalogue entry (not user data). Seeded from the CVMaker stack presets; entries
/// added from user input start unapproved.
/// </summary>
public sealed partial class Skill
{
    public static readonly Guid SeedNamespace = Guid.Parse("4b7c1d2e-9a3f-4c5d-8e6f-7a8b9c0d1e2f");

    private Skill()
    {
    }

    public Skill(Guid id, string slug, string name, string category, bool isApproved, Guid? createdByUserId)
    {
        Id = id;
        Slug = slug;
        Name = name.Trim();
        Category = category;
        IsApproved = isApproved;
        CreatedByUserId = createdByUserId;
    }

    public Guid Id { get; private set; }

    public string Slug { get; private set; } = string.Empty;

    public string Name { get; private set; } = string.Empty;

    /// <summary>Category key compatible with the CVMaker editor (lang, backend, frontend, data, …).</summary>
    public string Category { get; private set; } = string.Empty;

    public bool IsApproved { get; private set; }

    public Guid? CreatedByUserId { get; private set; }

    public static Guid SeedId(string slug) => DeterministicGuid.Create(SeedNamespace, slug);

    /// <summary>URL-safe identifier: <c>C#</c> → <c>csharp</c>, <c>ASP.NET Core</c> → <c>aspnet-core</c>.</summary>
    public static string ToSlug(string name)
    {
        ArgumentNullException.ThrowIfNull(name);
        var value = name.Trim().ToLowerInvariant()
            .Replace("asp.net", "aspnet", StringComparison.Ordinal)
            .Replace("c++", "cpp", StringComparison.Ordinal)
            .Replace("c#", "csharp", StringComparison.Ordinal)
            .Replace("f#", "fsharp", StringComparison.Ordinal);
        if (value.StartsWith(".net", StringComparison.Ordinal))
        {
            value = "dotnet" + value[4..];
        }

        value = value.Replace(".net", "-dotnet", StringComparison.Ordinal)
            .Replace(".js", "js", StringComparison.Ordinal)
            .Replace("+", "plus", StringComparison.Ordinal)
            .Replace("#", "sharp", StringComparison.Ordinal);

        var folded = new StringBuilder();
        foreach (var character in value.Normalize(NormalizationForm.FormD))
        {
            if (CharUnicodeInfo.GetUnicodeCategory(character) != UnicodeCategory.NonSpacingMark)
            {
                folded.Append(character);
            }
        }

        return NonAlphanumeric().Replace(folded.ToString(), "-").Trim('-');
    }

    /// <summary>Normalized lookup key for aliases: lower case, single spaces.</summary>
    public static string ToAliasKey(string name)
    {
        ArgumentNullException.ThrowIfNull(name);
        return string.Join(' ', name.Trim().ToLowerInvariant().Split(' ', StringSplitOptions.RemoveEmptyEntries));
    }

    [GeneratedRegex("[^a-z0-9]+")]
    private static partial Regex NonAlphanumeric();
}

/// <summary>Alternative spelling of a skill ("JS" → JavaScript, "k8s" → Kubernetes).</summary>
public sealed class SkillAlias
{
    private SkillAlias()
    {
    }

    public SkillAlias(string alias, Guid skillId)
    {
        Alias = Skill.ToAliasKey(alias);
        SkillId = skillId;
    }

    public string Alias { get; private set; } = string.Empty;

    public Guid SkillId { get; private set; }
}
