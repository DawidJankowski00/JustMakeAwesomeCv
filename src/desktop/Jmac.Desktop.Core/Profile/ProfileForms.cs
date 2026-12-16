using System.Globalization;
using Jmac.Desktop.Core.Resources;

namespace Jmac.Desktop.Core.Profile;

public enum FieldType
{
    Text,

    /// <summary>Several lines.</summary>
    Multiline,

    /// <summary>A day as yyyy-MM-dd.</summary>
    Date,

    /// <summary>A language level from the list.</summary>
    Level,
}

/// <summary>
/// A field of an entry's form: the API's name, the key of its label and its limits (the API's). <see cref="IsMore"/>: rarely
/// needed, so folded under More details (the same fields as in the web app).
/// </summary>
public sealed record FieldSpec(string Name, string Label, int Max, FieldType Type = FieldType.Text, bool Required = false, bool IsMore = false);

/// <summary>An entry's form: its fields and the rows of a position or a project.</summary>
public sealed record EntryForm(EntryKind Kind, IReadOnlyList<FieldSpec> Fields, int MaxItems = 0, bool ItemsHaveKind = false, bool HasPublicFlag = false)
{
    public bool HasItems => MaxItems > 0;
}

/// <summary>The forms of the profile entries, with the same fields and rules as the web app and the API.</summary>
public static class ProfileForms
{
    /// <summary>The longest text of a bullet or a project element.</summary>
    public const int ItemMaxLength = 1000;

    public const int MaxSkills = 300;
    public const int SkillNameMaxLength = 100;
    public const int SkillNoteMaxLength = 300;

    /// <summary>The fields the form does not show but keeps (the period a position shows is free text).</summary>
    public const string StartDate = "startDate";

    public const string EndDate = "endDate";

    /// <summary>The language levels a CV knows.</summary>
    public static readonly IReadOnlyList<string> LanguageLevels = ["Native", "Fluent", "Advanced", "Intermediate", "Basic"];

    /// <summary>The skill categories, in the order the CV shows them.</summary>
    public static readonly IReadOnlyList<string> SkillCategories =
        ["lang", "backend", "frontend", "mobile", "data", "ml", "messaging", "testing", "devops", "tools", "other"];

    private static readonly Dictionary<EntryKind, EntryForm> Forms = new[]
    {
        new EntryForm(EntryKind.Certifications,
        [
            new("name", "mySkills.field.certName", 300, Required: true),
            new("issuer", "mySkills.field.issuer", 200),
            new("date", "mySkills.field.date", 40),
            new("expiresAt", "mySkills.field.expiresAt", 10, FieldType.Date, IsMore: true),
            new("credentialUrl", "mySkills.field.credentialUrl", 500, IsMore: true),
        ]),
        new EntryForm(EntryKind.Educations,
        [
            new("degree", "mySkills.field.degree", 300, Required: true),
            new("school", "mySkills.field.school", 300),
            new("start", "mySkills.field.start", 40),
            new("end", "mySkills.field.end", 40),
            new("location", "mySkills.field.location", 400, IsMore: true),
            new("description", "mySkills.field.description", 2000, FieldType.Multiline, IsMore: true),
        ]),
        new EntryForm(EntryKind.Languages,
        [
            new("name", "mySkills.field.languageName", 100, Required: true),
            new("level", "mySkills.field.level", 40, FieldType.Level),
        ]),
        new EntryForm(
            EntryKind.Projects,
            [
                new("name", "mySkills.field.projectName", 200, Required: true),
                new("link", "mySkills.field.link", 500, IsMore: true),
                new("tech", "mySkills.field.tech", 1000),
                new("descriptionPl", "mySkills.field.descriptionPl", 2000, FieldType.Multiline),
                new("descriptionEn", "mySkills.field.descriptionEn", 2000, FieldType.Multiline),
            ],
            MaxItems: 40,
            ItemsHaveKind: true,
            HasPublicFlag: true),
        new EntryForm(
            EntryKind.Experiences,
            [
                new("role", "mySkills.field.role", 200, Required: true),
                new("company", "mySkills.field.company", 300, Required: true),
                new("location", "mySkills.field.location", 400, IsMore: true),
                new("start", "mySkills.field.start", 40),
                new("end", "mySkills.field.end", 40),
                new("tech", "mySkills.field.tech", 1000, IsMore: true),
                new("summary", "mySkills.field.summary", 2000, FieldType.Multiline, IsMore: true),
            ],
            MaxItems: 30),
    }.ToDictionary(form => form.Kind);

    public static EntryForm Form(EntryKind kind) => Forms[kind];

    /// <summary>What the list calls an entry.</summary>
    public static string Heading(ProfileEntry entry)
    {
        ArgumentNullException.ThrowIfNull(entry);
        return entry.Kind switch
        {
            EntryKind.Experiences => $"{entry.Field("role")} — {entry.Field("company")}",
            EntryKind.Educations => entry.Field("degree") ?? string.Empty,
            _ => entry.Field("name") ?? string.Empty,
        };
    }

    /// <summary>One line of details under the heading; a certificate past its date says so.</summary>
    public static string Details(ProfileEntry entry, DateOnly today)
    {
        ArgumentNullException.ThrowIfNull(entry);
        return entry.Kind switch
        {
            EntryKind.Experiences => Join(Period(entry), entry.Field("location"), entry.Field("tech")),
            EntryKind.Projects => Join(entry.Field("tech"), entry.Field("link")),
            EntryKind.Certifications => Join(entry.Field("issuer"), entry.Field("date"), Expiry(entry, today)),
            EntryKind.Educations => Join(entry.Field("school"), Period(entry)),
            _ => LevelName(entry.Field("level")) ?? string.Empty,
        };
    }

    /// <summary>A language level in the interface language (one outside the list as it is).</summary>
    public static string? LevelName(string? level) =>
        level is not null && LanguageLevels.Contains(level) ? Texts.Get($"mySkills.languageLevel.{level}") : level;

    /// <summary>A skill category in the interface language (one outside the list as it is).</summary>
    public static string CategoryName(string category) =>
        SkillCategories.Contains(category) ? Texts.Get($"mySkills.category.{category}") : category;

    /// <summary>Why a field's value is refused, or null.</summary>
    public static string? FieldError(FieldSpec field, string value)
    {
        ArgumentNullException.ThrowIfNull(field);
        ArgumentNullException.ThrowIfNull(value);
        var text = value.Trim();
        if (text.Length == 0)
        {
            return field.Required ? Texts.Get("mySkills.error.required") : null;
        }

        if (text.Length > field.Max)
        {
            return Texts.Format("mySkills.error.tooLong", field.Max);
        }

        return field.Type == FieldType.Date && !IsDay(text) ? Texts.Get("mySkills.error.date") : null;
    }

    /// <summary>Why a row's text is refused, or null.</summary>
    public static string? ItemError(string value)
    {
        ArgumentNullException.ThrowIfNull(value);
        return value.Trim().Length > ItemMaxLength ? Texts.Format("mySkills.error.tooLong", ItemMaxLength) : null;
    }

    /// <summary>Why the years of a skill are refused, or null (the API keeps one decimal place).</summary>
    public static string? YearsError(string value)
    {
        ArgumentNullException.ThrowIfNull(value);
        return Number(value) switch
        {
            null when value.Trim().Length == 0 => null,
            null or < 0 or > 60 => Texts.Format("mySkills.error.between", 0, 60),
            { } years when years * 10 != decimal.Truncate(years * 10) => Texts.Get("mySkills.error.oneDecimal"),
            _ => null,
        };
    }

    /// <summary>Why the year a skill was last used is refused, or null.</summary>
    public static string? LastUsedError(string value)
    {
        ArgumentNullException.ThrowIfNull(value);
        return value.Trim().Length == 0 || Number(value) is >= 1970 and <= 2100 and { Scale: 0 } ? null : Texts.Get("mySkills.error.year");
    }

    /// <summary>A number as typed ("2.5" and "2,5" are the same), or null.</summary>
    public static decimal? Number(string value)
    {
        ArgumentNullException.ThrowIfNull(value);
        return decimal.TryParse(value.Trim().Replace(',', '.'), NumberStyles.AllowDecimalPoint | NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var number)
            ? number
            : null;
    }

    private static string? Expiry(ProfileEntry entry, DateOnly today)
    {
        if (entry.Field("expiresAt") is not { } day || !DateOnly.TryParseExact(day, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var expires))
        {
            return null;
        }

        return Texts.Format(expires < today ? "mySkills.expired" : "mySkills.validUntil", day);
    }

    private static string? Period(ProfileEntry entry)
    {
        var (start, end) = (entry.Field("start"), entry.Field("end"));
        return start is null && end is null ? null : $"{start}–{end}";
    }

    private static bool IsDay(string value) =>
        DateOnly.TryParseExact(value, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out _);

    private static string Join(params string?[] parts) => string.Join(" · ", parts.Where(part => !string.IsNullOrWhiteSpace(part)));
}
