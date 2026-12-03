using System.Text;
using System.Text.RegularExpressions;
using Jmac.SharedKernel.Contracts;

namespace Jmac.Modules.Profile.Features;

/// <summary>An entry of a document that passed the checks: only facts written in the text, in the text's language.</summary>
internal sealed record CheckedEntry(
    string Kind,
    string Quote,
    string Name,
    string? Organization,
    string? Location,
    string? Start,
    string? End,
    string? Level,
    string? Link,
    string? Description,
    string? Tech,
    IReadOnlyList<string> Bullets);

/// <summary>
/// The text of a CV or LinkedIn PDF, for checking what a model (or Claude) says is in it (rule 2): an entry is kept
/// only when its quote and its name are in the text; any other field that is not in the text is left out. Text in
/// sections about other people (recommendations, references, "people also viewed") is never used. Comparison
/// ignores case, punctuation, line breaks and spacing, so a quote copied across a line break still matches.
/// </summary>
internal sealed partial class CheckedDocument
{
    private const int MaxName = 200;
    private const int MaxField = 100;
    private const int MaxLink = 500;
    private const int MaxText = 1000;
    private const int MaxBullets = 30;

    /// <summary>Sections about other people: nothing in them is about the user.</summary>
    private static readonly HashSet<string> OtherPeople = new(StringComparer.Ordinal)
    {
        "recommendations", "recommendation", "rekomendacje", "rekomendacja", "referencje", "references", "polecenia",
        "people also viewed", "osoby przeglądały również", "endorsements", "potwierdzenia umiejętności",
    };

    /// <summary>Headings that start a section about the user again.</summary>
    private static readonly HashSet<string> OwnSections = new(StringComparer.Ordinal)
    {
        "experience", "work experience", "doświadczenie", "doświadczenie zawodowe", "education", "wykształcenie", "edukacja",
        "skills", "umiejętności", "top skills", "najważniejsze umiejętności", "languages", "języki", "języki obce",
        "certifications", "certyfikaty", "certyfikaty i licencje", "licenses certifications", "projects", "projekty",
        "summary", "podsumowanie", "about", "informacje", "contact", "kontakt", "honors awards", "nagrody",
        "publications", "publikacje", "courses", "kursy", "interests", "zainteresowania", "volunteering", "wolontariat",
    };

    private readonly string _text;
    private readonly List<(int Start, int End)> _otherPeople = [];

    public CheckedDocument(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        var builder = new StringBuilder(" ");
        var inOther = false;
        var otherStart = 0;
        foreach (var raw in text.Split('\n'))
        {
            var line = Normalize(raw);
            if (line.Length == 0)
            {
                continue;
            }

            if (OtherPeople.Contains(line))
            {
                if (!inOther)
                {
                    inOther = true;
                    otherStart = builder.Length;
                }
            }
            else if (inOther && OwnSections.Contains(line))
            {
                inOther = false;
                _otherPeople.Add((otherStart, builder.Length));
            }

            builder.Append(line).Append(' ');
        }

        if (inOther)
        {
            _otherPeople.Add((otherStart, builder.Length));
        }

        _text = builder.ToString();
    }

    /// <summary>Text comparison form: lower case, letters, digits, "#" and "+" (C#, C++), single spaces.</summary>
    public static string Normalize(string? value) =>
        NotWord().Replace((value ?? string.Empty).Replace("­", string.Empty, StringComparison.Ordinal).ToLowerInvariant(), " ").Trim();

    /// <summary>"pl" or "en": the language given, else Polish when the text has Polish letters.</summary>
    public string Language(string? given)
    {
        if (given is "pl" or "en")
        {
            return given;
        }

        return PolishLetters().Count(_text) >= 5 ? "pl" : "en";
    }

    /// <summary>Checks one entry; null with the reason when it is not used.</summary>
    public (CheckedEntry? Entry, string? Reason) Check(DocumentEntry entry)
    {
        ArgumentNullException.ThrowIfNull(entry);
        var kind = entry.Kind?.Trim().ToLowerInvariant();
        if (kind is null || !DocumentEntryKinds.All.Contains(kind))
        {
            return (null, "kind_unknown");
        }

        switch (Find(entry.Quote, minLength: 1))
        {
            case Found.No:
                return (null, "quote_not_in_text");
            case Found.OtherPerson:
                return (null, "other_person");
        }

        var name = Fact(entry.Name, MaxName);
        if (name is null)
        {
            return (null, Find(entry.Name, minLength: 1) == Found.OtherPerson ? "other_person" : "name_not_in_text");
        }

        var organization = Fact(entry.Organization, MaxName);
        if (kind == DocumentEntryKinds.Experience && organization is null)
        {
            return (null, "company_not_in_text");
        }

        var bullets = (entry.Bullets ?? [])
            .Select(b => Fact(b, MaxText))
            .OfType<string>()
            .Distinct(StringComparer.Ordinal)
            .Take(MaxBullets)
            .ToList();
        var tech = (entry.Tech ?? string.Empty)
            .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(t => Fact(t, MaxField))
            .OfType<string>()
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        return (new CheckedEntry(
            kind,
            entry.Quote!.Trim(),
            name,
            organization,
            Fact(entry.Location, MaxField),
            Fact(entry.Start, MaxField),
            Fact(entry.End, MaxField),
            Fact(entry.Level, MaxField),
            Fact(entry.Link, MaxLink),
            Fact(entry.Description, MaxText),
            tech.Count == 0 ? null : Cut(string.Join(", ", tech), MaxText),
            bullets), null);
    }

    /// <summary>The value as given when it is written in the user's part of the text; otherwise null.</summary>
    private string? Fact(string? value, int max) =>
        string.IsNullOrWhiteSpace(value) || value.Trim().Length > max || Find(value, minLength: 1) != Found.Yes ? null : value.Trim();

    private Found Find(string? value, int minLength)
    {
        var needle = Normalize(value);
        if (needle.Length < minLength)
        {
            return Found.No;
        }

        var padded = $" {needle} ";
        var at = _text.IndexOf(padded, StringComparison.Ordinal);
        if (at < 0)
        {
            return Found.No;
        }

        for (; at >= 0; at = _text.IndexOf(padded, at + 1, StringComparison.Ordinal))
        {
            if (!_otherPeople.Exists(range => at + 1 >= range.Start && at + 1 < range.End))
            {
                return Found.Yes;
            }
        }

        return Found.OtherPerson;
    }

    private static string Cut(string value, int max) => value.Length <= max ? value : value[..max].TrimEnd(',', ' ');

    [GeneratedRegex("[^\\p{L}\\p{N}#+]+")]
    private static partial Regex NotWord();

    [GeneratedRegex("[ąćęłńóśźż]")]
    private static partial Regex PolishLetters();

    private enum Found
    {
        No,
        Yes,
        OtherPerson,
    }
}
