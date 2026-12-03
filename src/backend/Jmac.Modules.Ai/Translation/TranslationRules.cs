using System.Text.RegularExpressions;
using Jmac.SharedKernel.Contracts;

namespace Jmac.Modules.Ai.Translation;

/// <summary>
/// A translation may only translate: it keeps every number (dates included), every technology of the catalogue and every
/// name-like word of the source (GitHub, AWS, C#, Node.js, S3), and adds none. Polish endings after a name are allowed
/// ("GitHubie" keeps "GitHub"); a technology is compared by the catalogue, so its name has to stay as it is.
/// </summary>
internal static partial class TranslationRules
{
    public static (IReadOnlyList<string> Missing, IReadOnlyList<string> Added) Compare(
        string source, string translation, IReadOnlyList<CatalogSkillMatch> sourceTechnologies, IReadOnlyList<CatalogSkillMatch> translationTechnologies)
    {
        var missing = new List<string>();
        var added = new List<string>();

        var numbers = Numbers(source);
        var translatedNumbers = Numbers(translation);
        missing.AddRange(numbers.Where(n => !translatedNumbers.Contains(n)));
        added.AddRange(translatedNumbers.Where(n => !numbers.Contains(n)));

        var technologies = sourceTechnologies.Select(t => t.Name).ToHashSet(StringComparer.Ordinal);
        var translatedTechnologies = translationTechnologies.Select(t => t.Name).ToHashSet(StringComparer.Ordinal);
        missing.AddRange(technologies.Where(t => !translatedTechnologies.Contains(t)));
        added.AddRange(translatedTechnologies.Where(t => !technologies.Contains(t)));

        var names = Names(source);
        var translatedNames = Names(translation);
        missing.AddRange(names.Where(name => !translatedNames.Any(other => Same(other, name)) && !missing.Contains(name)));
        added.AddRange(translatedNames.Where(other => !names.Any(name => Same(other, name)) && !added.Contains(other)));

        return (missing, added);
    }

    /// <summary>The digit groups: "5,5" and "5.5", or "1 000" and "1,000", are the same.</summary>
    internal static IReadOnlyList<string> Numbers(string text) =>
        [.. Digits().Matches(text).Select(m => m.Value).Distinct(StringComparer.Ordinal)];

    /// <summary>
    /// Words that stay the same in both languages: with a capital letter after the first one (GitHub, AWS, iOS, .NET), with
    /// a digit and a capital letter (S3, EC2, 2FA) or with # or + (C#, C++). Lower-case technologies (Node.js) are compared
    /// through the catalogue.
    /// </summary>
    internal static IReadOnlyList<string> Names(string text)
    {
        var names = new List<string>();
        foreach (var raw in text.Split((char[])[' ', '\t', '\n', '\r', '/', '(', ')', '[', ']', ',', ';', ':', '!', '?', '"', '„', '”', '“', '«', '»'], StringSplitOptions.RemoveEmptyEntries))
        {
            var word = raw.TrimEnd('.', '\'', '’', '-', '–').TrimStart('\'', '’');
            if (word.Length < 2 || !word.Any(char.IsLetter))
            {
                continue;
            }

            var nameLike = word.Skip(1).Any(char.IsUpper)
                || (word.Any(char.IsDigit) && word.Any(char.IsUpper))
                || word.Contains('#', StringComparison.Ordinal) || word.Contains('+', StringComparison.Ordinal);
            if (nameLike && !names.Contains(word, StringComparer.Ordinal))
            {
                names.Add(word);
            }
        }

        return names;
    }

    /// <summary>The same name, with or without a Polish ending, in either text.</summary>
    private static bool Same(string first, string second) => Inflected(first, second) || Inflected(second, first);

    /// <summary>The same name, or the name with a Polish ending ("GitHubie", "AWS-ie", "Azure'a").</summary>
    private static bool Inflected(string word, string name) =>
        word.Equals(name, StringComparison.Ordinal)
        || (word.StartsWith(name, StringComparison.Ordinal) && word.Length - name.Length <= 4 && word[name.Length..].All(c => char.IsLower(c) || c is '-' or '\'' or '’'));

    [GeneratedRegex(@"\d+")]
    private static partial Regex Digits();
}
