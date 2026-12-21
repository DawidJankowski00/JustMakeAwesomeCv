using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Jmac.SharedKernel.Results;

namespace Jmac.Modules.Cv.Domain;

/// <summary>What an edit does. Starts at 1, so an edit without an operation is refused instead of being a Set.</summary>
public enum CvEditOperation
{
    /// <summary>Gives a field a new value.</summary>
    Set = 1,

    /// <summary>Replaces a piece of a field's text, which has to be there exactly once.</summary>
    ReplaceText = 2,

    /// <summary>Adds an entry to a list.</summary>
    Add = 3,

    /// <summary>Removes an entry of a list.</summary>
    Remove = 4,

    /// <summary>Moves an entry to another position of its list.</summary>
    Move = 5,
}

/// <summary>
/// One change of one place of a CV. A place is a field (<c>summary</c>, <c>personal.title</c>, <c>settings.breaks.projects</c>,
/// <c>experience[0].description</c>), an entry (<c>experience[0]</c>) or, to add an entry, a list (<c>experience</c>).
/// </summary>
/// <param name="Op">What to do.</param>
/// <param name="Place">Where, with the positions the earlier edits of the same list of edits left.</param>
/// <param name="Value">The new value (Set), the text put in (ReplaceText) or the fields of the new entry (Add).</param>
/// <param name="Expected">
/// What is there now: the field's value (Set), or for an entry (Remove, Move) an object with one or more of its fields.
/// </param>
/// <param name="Find">The text to replace (ReplaceText).</param>
/// <param name="To">The position of the entry afterwards, from 0 (Move; Add, where the end is the default).</param>
public sealed record CvEdit(
    CvEditOperation Op, string Place, JsonElement? Value = null, JsonElement? Expected = null, string? Find = null, int? To = null);

/// <summary>One change that was made: the place, and what was there before and after (null when there was nothing). MovedTo: the place of a moved entry afterwards.</summary>
public sealed record CvChange(CvEditOperation Op, string Place, JsonElement? Before, JsonElement? After, string? MovedTo = null);

/// <summary>
/// Applies edits to the CVMaker JSON of a CV: all of them, or none with the reason. Fields the schema does not know stay as they
/// are and cannot be changed here; the photo cannot be changed either.
/// </summary>
public static partial class CvEdits
{
    /// <summary>The limits of the web app's structure check: a CV beyond them could not be opened again.</summary>
    public const int MaxTextLength = 20_000;
    public const int MaxEntries = 100;

    private const string InvalidPlace = "cv_edit_place_invalid";
    private const string InvalidValue = "cv_edit_value_invalid";

    private delegate bool ValueCheck(JsonElement value);

    private static readonly ValueCheck Text = value => value.ValueKind == JsonValueKind.String && value.GetString()!.Length <= MaxTextLength;
    private static readonly ValueCheck Flag = value => value.ValueKind is JsonValueKind.True or JsonValueKind.False;

    private static ValueCheck OneOf(params string[] allowed) =>
        value => value.ValueKind == JsonValueKind.String && allowed.Contains(value.GetString(), StringComparer.Ordinal);

    private static Dictionary<string, ValueCheck> Fields(ValueCheck check, params string[] names) =>
        names.ToDictionary(name => name, _ => check, StringComparer.Ordinal);

    /// <summary>Texts at the top level of the CV.</summary>
    private static readonly Dictionary<string, ValueCheck> TopFields = Fields(Text, "summary", "skills", "interests", "consent");

    /// <summary>The templates of packages/cv-engine (a test compares them): with another one the CV would silently look like the default.</summary>
    internal static readonly string[] TemplateIds =
    [
        "awesome", "ats", "terminal", "github", "slate", "midnight", "compact", "timeline", "cards", "swiss",
        "elegant", "split", "nordic", "blueprint", "editor", "notebook", "brutal", "bento", "corporate", "magazine",
        "ribbon", "soft", "monogram", "angle", "column", "aurora", "typewriter", "moderncv", "frame", "portrait",
        "modern", "classic", "minimal", "creative", "executive", "dense", "rail", "ledger", "kernel", "stripe",
        "duo",
    ];

    private static readonly Dictionary<string, Dictionary<string, ValueCheck>> Groups = new(StringComparer.Ordinal)
    {
        ["personal"] = Fields(Text, "fullName", "title", "email", "phone", "location", "website", "linkedin", "github"),
        ["extra"] = new(Fields(Text, "disabilityDegree", "other"), StringComparer.Ordinal) { ["disability"] = Flag },
        ["settings"] = new(StringComparer.Ordinal)
        {
            ["template"] = OneOf(TemplateIds),
            ["font"] = OneOf("inter", "plex", "sourcesans", "jetbrains", "mono", "merriweather", "playfair"),
            ["lang"] = OneOf("pl", "en"),
            ["accent"] = value => value.ValueKind == JsonValueKind.String && Accent().IsMatch(value.GetString()!),
            ["showExample"] = Flag,
            ["fit"] = value => value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out var pages) && pages is >= 0 and <= 2,
        },
    };

    /// <summary>Sections that can start on a new page (<c>settings.breaks</c>).</summary>
    private static readonly Dictionary<string, ValueCheck> Breaks = Fields(
        Flag, "summary", "experience", "projects", "skills", "education", "certifications", "languages", "interests", "additional");

    private static readonly Dictionary<string, Dictionary<string, ValueCheck>> Lists = new(StringComparer.Ordinal)
    {
        ["experience"] = Entry("role", "company", "start", "end", "location", "description", "tech"),
        ["education"] = Entry("degree", "school", "start", "end", "location", "description"),
        ["projects"] = Entry("name", "link", "description", "tech"),
        ["certifications"] = Entry("name", "issuer", "date"),
        ["languages"] = new(StringComparer.Ordinal)
        {
            ["name"] = Text,
            ["level"] = OneOf("", "Native", "Fluent", "Advanced", "Intermediate", "Basic"),
        },
    };

    /// <summary>
    /// Contact and health data: the assistant never sees them, so it cannot say what is there now. Every other place with a value
    /// needs the expected one.
    /// </summary>
    private static readonly HashSet<string> HiddenFromAssistants = new(StringComparer.Ordinal)
    {
        "personal.email", "personal.phone", "personal.location", "personal.website", "personal.linkedin", "personal.github",
        "extra.disability", "extra.disabilityDegree",
    };

    private static Dictionary<string, ValueCheck> Entry(params string[] texts) =>
        new(Fields(Text, texts), StringComparer.Ordinal) { ["pageBreak"] = Flag };

    /// <summary>The edited content (not validated as a CV yet) and what changed; the given JSON is not touched.</summary>
    public static Result<(JsonElement Content, IReadOnlyList<CvChange> Changes)> Apply(string json, IReadOnlyList<CvEdit> edits)
    {
        ArgumentNullException.ThrowIfNull(edits);
        if (JsonNode.Parse(json) is not JsonObject root)
        {
            return Error.Validation("cv_content_invalid", "CV content must be a JSON object in the CVMaker format.");
        }

        var changes = new List<CvChange>();
        for (var index = 0; index < edits.Count; index++)
        {
            var edit = edits[index];
            var result = Apply(root, edit);
            if (!result.IsSuccess)
            {
                return result.Error with
                {
                    Details = new Dictionary<string, object?> { ["edit"] = index, ["place"] = edit.Place },
                };
            }

            if (result.Value is { } change)
            {
                changes.Add(change);
            }
        }

        return changes.Count == 0
            ? Error.Validation("cv_edit_nothing_changes", "The CV already is as these edits would leave it.")
            : (JsonSerializer.SerializeToElement(root), changes);
    }

    /// <summary>The change, or null when the place already has the value.</summary>
    private static Result<CvChange?> Apply(JsonObject root, CvEdit edit)
    {
        switch (edit.Op)
        {
            case CvEditOperation.Set:
            case CvEditOperation.ReplaceText:
                var field = FindField(root, edit.Place);
                if (!field.IsSuccess)
                {
                    return field.Error;
                }

                return edit.Op == CvEditOperation.Set ? Set(field.Value, edit) : ReplaceText(field.Value, edit);
            case CvEditOperation.Add:
                return Add(root, edit);
            case CvEditOperation.Remove:
            case CvEditOperation.Move:
                return RemoveOrMove(root, edit);
            default:
                return Error.Validation("cv_edit_operation_invalid", $"'{edit.Op}' is not an operation.");
        }
    }

    private static Result<CvChange?> Set(Field field, CvEdit edit)
    {
        if (edit.Value is not { } value || !field.Check(value))
        {
            return Error.Validation(InvalidValue, $"This value cannot be put in {edit.Place}.");
        }

        var before = field.Owner?[field.Name];
        if (edit.Expected is { } expected)
        {
            if (!SameValue(before, expected))
            {
                return Differs(edit.Place);
            }
        }
        else if (!IsEmpty(before) && !HiddenFromAssistants.Contains(edit.Place))
        {
            return Error.Validation("cv_edit_expected_missing", $"{edit.Place} has a value: say in expected what it is now.");
        }

        return SetValue(field, edit, JsonNode.Parse(value.GetRawText())!);
    }

    private static Result<CvChange?> ReplaceText(Field field, CvEdit edit)
    {
        if (string.IsNullOrEmpty(edit.Find) || edit.Value is not { ValueKind: JsonValueKind.String } value)
        {
            return Error.Validation(InvalidValue, "A text replacement needs find and a text as value.");
        }

        var text = TextOf(field.Owner?[field.Name]);
        var at = text?.IndexOf(edit.Find, StringComparison.Ordinal) ?? -1;
        if (at < 0)
        {
            return Error.Unprocessable("cv_edit_text_not_found", $"{edit.Place} does not have the text to replace.");
        }

        if (text!.IndexOf(edit.Find, at + 1, StringComparison.Ordinal) >= 0)
        {
            return Error.Unprocessable("cv_edit_text_ambiguous", $"{edit.Place} has the text to replace more than once: give more of the text around it.");
        }

        var replaced = JsonSerializer.SerializeToElement(string.Concat(text.AsSpan(0, at), value.GetString(), text.AsSpan(at + edit.Find.Length)));
        return field.Check(replaced)
            ? SetValue(field, edit, JsonNode.Parse(replaced.GetRawText())!)
            : Error.Validation(InvalidValue, $"This value cannot be put in {edit.Place}.");
    }

    private static Result<CvChange?> SetValue(Field field, CvEdit edit, JsonNode value)
    {
        var before = field.Owner?[field.Name];
        if (JsonNode.DeepEquals(before, value) || (IsEmpty(before) && IsEmpty(value)))
        {
            return Result<CvChange?>.Success(null);
        }

        var change = new CvChange(edit.Op, edit.Place, ToElement(before), ToElement(value));
        (field.Owner ?? field.CreateOwner())[field.Name] = value;
        return change;
    }

    private static Result<CvChange?> Add(JsonObject root, CvEdit edit)
    {
        if (!Lists.TryGetValue(edit.Place, out var fields))
        {
            return Error.Validation(InvalidPlace, $"'{edit.Place}' is not a list of the CV: {string.Join(", ", Lists.Keys)}.");
        }

        if (edit.Value is not { ValueKind: JsonValueKind.Object } value
            || value.EnumerateObject().Any(p => !fields.TryGetValue(p.Name, out var check) || !check(p.Value))
            || !value.EnumerateObject().Any(p => p.Value.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(p.Value.GetString())))
        {
            return Error.Validation(InvalidValue, $"A new entry of {edit.Place} needs at least one text, and only these fields: {string.Join(", ", fields.Keys)}.");
        }

        // The last of repeated names counts, as when the CV is read.
        var entry = new JsonObject();
        foreach (var property in value.EnumerateObject())
        {
            entry[property.Name] = JsonNode.Parse(property.Value.GetRawText());
        }

        if (root[edit.Place] is not JsonArray list)
        {
            if (root[edit.Place] is not null)
            {
                return Error.Validation(InvalidPlace, $"{edit.Place} of this CV is not a list.");
            }

            root[edit.Place] = list = [];
        }

        if (list.Count >= MaxEntries)
        {
            return Error.Validation("cv_edit_list_full", $"{edit.Place} has {MaxEntries} entries, the most allowed.");
        }

        var position = edit.To ?? list.Count;
        if (position < 0 || position > list.Count)
        {
            return Error.Validation(InvalidPlace, $"{edit.Place} has no position {position}.");
        }

        list.Insert(position, entry);
        return new CvChange(edit.Op, At(edit.Place, position), null, ToElement(entry));
    }

    private static Result<CvChange?> RemoveOrMove(JsonObject root, CvEdit edit)
    {
        var found = FindEntry(root, edit.Place);
        if (!found.IsSuccess)
        {
            return found.Error;
        }

        var (section, list, position, entry) = found.Value;
        if (edit.Expected is not { ValueKind: JsonValueKind.Object } expected
            || (!expected.EnumerateObject().Any() && entry.Any(p => !IsEmpty(p.Value))))
        {
            return Error.Validation("cv_edit_expected_missing", $"Say in expected which entry {edit.Place} is: an object with one or more of its fields.");
        }

        if (expected.EnumerateObject().Any(p => !SameValue(entry[p.Name], p.Value)))
        {
            return Differs(edit.Place);
        }

        if (edit.Op == CvEditOperation.Remove)
        {
            var removed = new CvChange(edit.Op, edit.Place, ToElement(entry), null);
            list.RemoveAt(position);
            return removed;
        }

        if (edit.To is not { } to || to < 0 || to >= list.Count)
        {
            return Error.Validation(InvalidPlace, $"to has to be a position of {section}: 0 to {list.Count - 1}.");
        }

        if (to == position)
        {
            return Result<CvChange?>.Success(null);
        }

        list.RemoveAt(position);
        list.Insert(to, entry);
        return new CvChange(edit.Op, edit.Place, ToElement(entry), ToElement(entry), At(section, to));
    }

    /// <summary>A field that can be changed. Owner is null when the CV does not have its group yet; CreateOwner adds it.</summary>
    private sealed record Field(JsonObject? Owner, string Name, ValueCheck Check, Func<JsonObject> CreateOwner);

    private static Result<Field> FindField(JsonObject root, string place)
    {
        if (TopFields.TryGetValue(place, out var top))
        {
            return new Field(root, place, top, () => root);
        }

        var dot = place.LastIndexOf('.');
        var (owner, name) = dot < 0 ? (place, string.Empty) : (place[..dot], place[(dot + 1)..]);
        if (owner == "personal" && name == "photo")
        {
            return Error.Validation("cv_edit_photo", "The photo can only be changed in the app.");
        }

        if (Groups.TryGetValue(owner, out var group) && group.TryGetValue(name, out var check))
        {
            return InGroup(root, owner, name, check, () => root);
        }

        if (owner == "settings.breaks" && Breaks.TryGetValue(name, out var pageBreak))
        {
            var settings = root["settings"];
            return settings is null or JsonObject
                ? InGroup(settings as JsonObject, "breaks", name, pageBreak, () => (JsonObject)(root["settings"] ??= new JsonObject()))
                : NotAGroup("settings");
        }

        if (name.Length > 0 && EntryPlace().Match(owner) is { Success: true } match && Lists.TryGetValue(match.Groups["list"].Value, out var fields)
            && fields.TryGetValue(name, out var ofEntry))
        {
            var entry = FindEntry(root, owner);
            return entry.IsSuccess ? new Field(entry.Value.Entry, name, ofEntry, () => entry.Value.Entry) : entry.Error;
        }

        return Error.Validation(InvalidPlace, $"'{place}' is not a field of a CV that can be changed.");
    }

    private static Result<Field> InGroup(JsonObject? parent, string group, string name, ValueCheck check, Func<JsonObject> createParent) =>
        parent?[group] switch
        {
            JsonObject owner => new Field(owner, name, check, () => owner),
            null => new Field(null, name, check, () =>
            {
                var owner = new JsonObject();
                createParent()[group] = owner;
                return owner;
            }),
            _ => NotAGroup(group),
        };

    private static Error NotAGroup(string group) => Error.Validation(InvalidPlace, $"{group} of this CV is not a group of fields.");

    private static Result<(string Section, JsonArray List, int Position, JsonObject Entry)> FindEntry(JsonObject root, string place)
    {
        if (EntryPlace().Match(place) is not { Success: true } match || !Lists.ContainsKey(match.Groups["list"].Value))
        {
            return Error.Validation(InvalidPlace, $"'{place}' is not an entry of a CV, e.g. experience[0].");
        }

        var section = match.Groups["list"].Value;
        if (root[section] is not JsonArray list
            || !int.TryParse(match.Groups["position"].Value, NumberStyles.None, CultureInfo.InvariantCulture, out var position)
            || position >= list.Count
            || list[position] is not JsonObject entry)
        {
            return Error.Unprocessable("cv_edit_entry_not_found", $"The CV has no entry {place}.");
        }

        return (section, list, position, entry);
    }

    private static string At(string section, int position) => string.Create(CultureInfo.InvariantCulture, $"{section}[{position}]");

    private static Error Differs(string place) =>
        Error.Unprocessable("cv_edit_expected_differs", $"{place} is not what the edit expected: read the CV again.");

    /// <summary>A missing value, an empty text and an unchecked box are the same for the user, and so for the expected value.</summary>
    private static bool SameValue(JsonNode? current, JsonElement expected)
    {
        var node = JsonNode.Parse(expected.GetRawText());
        return JsonNode.DeepEquals(current, node) || (IsEmpty(current) && IsEmpty(node));
    }

    private static bool IsEmpty([NotNullWhen(false)] JsonNode? node) =>
        node is null || node.GetValueKind() == JsonValueKind.False || TextOf(node)?.Length == 0;

    private static string? TextOf(JsonNode? node) => node is JsonValue value && value.TryGetValue(out string? text) ? text : null;

    private static JsonElement? ToElement(JsonNode? node) => node is null ? null : JsonSerializer.SerializeToElement(node);

    [GeneratedRegex(@"^(?<list>[a-z]+)\[(?<position>\d{1,3})\]\z", RegexOptions.CultureInvariant)]
    private static partial Regex EntryPlace();

    [GeneratedRegex(@"^#(?:[0-9a-fA-F]{3}|[0-9a-fA-F]{6})\z", RegexOptions.CultureInvariant)]
    private static partial Regex Accent();
}
