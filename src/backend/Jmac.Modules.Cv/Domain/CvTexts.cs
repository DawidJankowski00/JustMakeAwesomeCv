using System.Globalization;
using System.Text.Json;
using Jmac.SharedKernel.Contracts;

namespace Jmac.Modules.Cv.Domain;

/// <summary>
/// The texts of a CV that say what the user knows, with their places. Names of companies and schools, contact data and links are
/// left out: "github.com/ada" or a company called Oracle is no skill.
/// </summary>
internal static class CvTexts
{
    private static readonly string[] TopFields = ["summary", "skills", "interests"];

    private static readonly (string Group, string Field)[] GroupFields = [("personal", "title"), ("extra", "other")];

    private static readonly (string List, string[] Fields)[] Lists =
    [
        ("experience", ["role", "description", "tech"]),
        ("education", ["degree", "description"]),
        ("projects", ["name", "description", "tech"]),
        ("certifications", ["name"]),
    ];

    public static List<(string Place, TechnologyText Text)> Read(string json)
    {
        using var document = JsonDocument.Parse(json);
        var root = document.RootElement;
        var texts = new List<(string Place, TechnologyText Text)>();

        foreach (var (group, field) in GroupFields)
        {
            Add(Property(root, group), field, $"{group}.{field}");
        }

        foreach (var field in TopFields)
        {
            Add(root, field, field);
        }

        foreach (var (list, fields) in Lists)
        {
            if (Property(root, list) is not { ValueKind: JsonValueKind.Array } entries)
            {
                continue;
            }

            foreach (var (position, entry) in entries.EnumerateArray().Index())
            {
                foreach (var field in fields)
                {
                    Add(entry, field, string.Create(CultureInfo.InvariantCulture, $"{list}[{position}].{field}"));
                }
            }
        }

        return texts;

        void Add(JsonElement? owner, string field, string place)
        {
            if (Property(owner, field) is { ValueKind: JsonValueKind.String } value && value.GetString() is { } text && !string.IsNullOrWhiteSpace(text))
            {
                texts.Add((place, new TechnologyText(text, IsList: field is "skills" or "tech")));
            }
        }
    }

    private static JsonElement? Property(JsonElement? owner, string name) =>
        owner is { ValueKind: JsonValueKind.Object } value && value.TryGetProperty(name, out var property) ? property : null;
}
