using System.Text.Json;
using System.Text.Json.Nodes;

namespace Jmac.Mcp.IntegrationTests;

/// <summary>
/// The check Claude makes on a tool's structured answer that matters here: every property an object's schema lists in
/// <c>required</c> is present (a null value counts as present), in nested objects and array items too.
/// </summary>
internal static class OutputSchema
{
    public static IReadOnlyList<string> MissingRequired(JsonElement schema, JsonNode? answer)
    {
        var missing = new List<string>();
        Walk(schema, schema, answer, "$", missing);
        return missing;
    }

    private static void Walk(JsonElement root, JsonElement schema, JsonNode? node, string path, List<string> missing)
    {
        if (node is null || schema.ValueKind != JsonValueKind.Object)
        {
            return;
        }

        if (schema.TryGetProperty("$ref", out var reference))
        {
            Walk(root, Resolve(root, reference.GetString()!), node, path, missing);
            return;
        }

        foreach (var keyword in new[] { "anyOf", "oneOf", "allOf" })
        {
            if (schema.TryGetProperty(keyword, out var options))
            {
                foreach (var option in options.EnumerateArray())
                {
                    Walk(root, option, node, path, missing);
                }
            }
        }

        if (node is JsonObject obj)
        {
            if (schema.TryGetProperty("required", out var required))
            {
                missing.AddRange(required.EnumerateArray()
                    .Select(name => name.GetString()!)
                    .Where(name => !obj.ContainsKey(name))
                    .Select(name => $"{path}.{name}"));
            }

            if (schema.TryGetProperty("properties", out var properties))
            {
                foreach (var property in properties.EnumerateObject())
                {
                    if (obj.TryGetPropertyValue(property.Name, out var value))
                    {
                        Walk(root, property.Value, value, $"{path}.{property.Name}", missing);
                    }
                }
            }
        }
        else if (node is JsonArray array && schema.TryGetProperty("items", out var items))
        {
            for (var i = 0; i < array.Count; i++)
            {
                Walk(root, items, array[i], $"{path}[{i}]", missing);
            }
        }
    }

    /// <summary>A local reference (<c>#/…</c>, JSON Pointer) inside the same schema.</summary>
    private static JsonElement Resolve(JsonElement root, string reference)
    {
        var current = root;
        foreach (var part in reference.TrimStart('#').Split('/', StringSplitOptions.RemoveEmptyEntries))
        {
            var name = part.Replace("~1", "/", StringComparison.Ordinal).Replace("~0", "~", StringComparison.Ordinal);
            current = current.ValueKind == JsonValueKind.Array ? current[int.Parse(name, System.Globalization.CultureInfo.InvariantCulture)] : current.GetProperty(name);
        }

        return current;
    }
}
