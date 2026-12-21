using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Jmac.Mcp.Tools;

/// <summary>
/// What differs between two contents of a CV, by place, in the words of the edits: what an undo or a redo changed. Entries of
/// a list are compared as entries, so a removed one is one change and not a change of every entry after it.
/// </summary>
internal static class CvDiff
{
    public static List<CvPlaceChange> Between(JsonElement before, JsonElement after)
    {
        var changes = new List<CvPlaceChange>();
        CompareFields(string.Empty, JsonNode.Parse(before.GetRawText()) as JsonObject ?? [], JsonNode.Parse(after.GetRawText()) as JsonObject ?? [], changes);
        return changes;
    }

    private static void CompareFields(string prefix, JsonObject before, JsonObject after, List<CvPlaceChange> changes)
    {
        foreach (var name in before.Select(field => field.Key).Union(after.Select(field => field.Key), StringComparer.Ordinal))
        {
            Compare(prefix.Length == 0 ? name : $"{prefix}.{name}", before[name], after[name], changes);
        }
    }

    private static void Compare(string place, JsonNode? before, JsonNode? after, List<CvPlaceChange> changes)
    {
        if (JsonNode.DeepEquals(before, after))
        {
            return;
        }

        if (before is JsonObject or null && after is JsonObject or null)
        {
            CompareFields(place, before as JsonObject ?? [], after as JsonObject ?? [], changes);
        }
        else if (before is JsonArray or null && after is JsonArray or null)
        {
            CompareLists(place, before as JsonArray ?? [], after as JsonArray ?? [], changes);
        }
        else
        {
            changes.Add(new CvPlaceChange("set", place, null, Element(before), Element(after), Hidden: false));
        }
    }

    private static void CompareLists(string place, JsonArray before, JsonArray after, List<CvPlaceChange> changes)
    {
        var same = SameEntries(before, after);
        var removed = Enumerable.Range(0, before.Count).Except(same.Select(pair => pair.Before)).ToList();
        var added = Enumerable.Range(0, after.Count).Except(same.Select(pair => pair.After)).ToList();

        // The same entry gone from one position and new at another one: it was moved.
        foreach (var from in removed.ToList())
        {
            var to = added.FindIndex(position => JsonNode.DeepEquals(before[from], after[position]));
            if (to >= 0)
            {
                changes.Add(new CvPlaceChange("move", At(place, from), At(place, added[to]), Element(before[from]), Element(after[added[to]]), Hidden: false));
                removed.Remove(from);
                added.RemoveAt(to);
            }
        }

        // Changed entries: between the same unchanged neighbours, one after another.
        foreach (var from in removed.ToList())
        {
            var gap = same.Count(pair => pair.Before < from);
            var to = added.FindIndex(position => same.Count(pair => pair.After < position) == gap);
            if (to >= 0 && before[from] is JsonObject old && after[added[to]] is JsonObject changed)
            {
                CompareFields(At(place, added[to]), old, changed, changes);
                removed.Remove(from);
                added.RemoveAt(to);
            }
        }

        changes.AddRange(removed.Select(position => new CvPlaceChange("remove", At(place, position), null, Element(before[position]), null, Hidden: false)));
        changes.AddRange(added.Select(position => new CvPlaceChange("add", At(place, position), null, null, Element(after[position]), Hidden: false)));
    }

    /// <summary>The longest run of entries that are in both lists in the same order.</summary>
    private static List<(int Before, int After)> SameEntries(JsonArray before, JsonArray after)
    {
        var lengths = new int[before.Count + 1, after.Count + 1];
        for (var i = before.Count - 1; i >= 0; i--)
        {
            for (var j = after.Count - 1; j >= 0; j--)
            {
                lengths[i, j] = JsonNode.DeepEquals(before[i], after[j])
                    ? lengths[i + 1, j + 1] + 1
                    : Math.Max(lengths[i + 1, j], lengths[i, j + 1]);
            }
        }

        var same = new List<(int, int)>();
        for (int i = 0, j = 0; i < before.Count && j < after.Count;)
        {
            if (JsonNode.DeepEquals(before[i], after[j]))
            {
                same.Add((i++, j++));
            }
            else if (lengths[i + 1, j] >= lengths[i, j + 1])
            {
                i++;
            }
            else
            {
                j++;
            }
        }

        return same;
    }

    private static string At(string place, int position) => string.Create(CultureInfo.InvariantCulture, $"{place}[{position}]");

    private static JsonElement? Element(JsonNode? node) => node is null ? null : JsonSerializer.SerializeToElement(node);
}
