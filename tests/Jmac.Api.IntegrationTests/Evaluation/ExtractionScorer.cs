using Jmac.Modules.Ai.Features;

namespace Jmac.Api.IntegrationTests.Evaluation;

/// <summary>One scored field of an extraction.</summary>
public sealed record FieldResult(string Field, bool Ok, string Expected, string? Actual);

/// <summary>
/// The score of one extraction: the fields, the key skills it missed, and the skills it named that the offer
/// text does not contain (a sign of invented skills). <see cref="Error"/> is set when the request failed.
/// </summary>
public sealed record ExtractionResult(
    string OfferId,
    IReadOnlyList<FieldResult> Fields,
    int ExpectedSkills,
    IReadOnlyList<string> MissingSkills,
    int ExtractedSkills,
    IReadOnlyList<string> UngroundedSkills,
    string? Error = null)
{
    public static ExtractionResult Failed(EvaluationOffer offer, string error)
    {
        ArgumentNullException.ThrowIfNull(offer);
        return new(
            offer.Id,
            [.. ExtractionScorer.FieldNames.Select(field => new FieldResult(field, false, "-", null))],
            offer.Expected.Skills.Count,
            offer.Expected.Skills,
            0,
            [],
            error);
    }
}

/// <summary>Compares an extraction with the expected values of an evaluation offer.</summary>
public static class ExtractionScorer
{
    public static readonly IReadOnlyList<string> FieldNames = ["title", "company", "location", "workMode", "seniority", "salary", "language"];

    public static ExtractionResult Score(EvaluationOffer offer, OfferExtractionResponse response)
    {
        ArgumentNullException.ThrowIfNull(offer);
        ArgumentNullException.ThrowIfNull(response);
        var expected = offer.Expected;

        static FieldResult Text(string field, IReadOnlyList<string?> accepted, string? actual) =>
            new(field, MatchesText(accepted, actual), Describe(accepted), actual);

        var salary = response.SalaryMin is null && response.SalaryMax is null
            ? null
            : $"{response.SalaryMin}-{response.SalaryMax} {response.SalaryCurrency} / {response.SalaryPeriod}";
        var fields = new List<FieldResult>
        {
            Text("title", expected.Title, response.Title),
            Text("company", expected.Company, response.Company),
            Text("location", expected.Location, response.Location),
            new("workMode", expected.WorkMode.Contains(response.WorkMode.ToString(), StringComparer.Ordinal), string.Join(" | ", expected.WorkMode), response.WorkMode.ToString()),
            Text("seniority", expected.Seniority, response.Seniority),
            new("salary", expected.Salary.Any(accepted => MatchesSalary(accepted, response)), string.Join(" | ", expected.Salary.Select(s => s is null ? "(none)" : $"{s.Min}-{s.Max} {s.Currency} / {s.Period}")), salary),
            new("language", expected.Language.Contains(response.Language ?? string.Empty, StringComparer.Ordinal), string.Join(" | ", expected.Language), response.Language),
        };

        var extracted = response.RequiredSkills.Concat(response.NiceToHaveSkills).ToList();
        var names = extracted
            .SelectMany(skill => new[] { skill.Name, skill.CatalogName })
            .OfType<string>()
            .Select(EvaluationText.Normalize)
            .Where(name => name.Length > 0)
            .ToList();
        var missing = expected.Skills
            .Where(skill => !skill.Split('|').Select(EvaluationText.Normalize).Any(alternative => names.Exists(name => EvaluationText.ContainsPhrase(name, alternative))))
            .ToList();

        var text = new OfferText(offer.Text);
        var ungrounded = extracted.Where(skill => !text.Names(skill.Name)).Select(skill => skill.Name).ToList();

        return new ExtractionResult(offer.Id, fields, expected.Skills.Count, missing, extracted.Count, ungrounded);
    }

    /// <summary>Whether the offer text names this skill (as a phrase, or every word of it).</summary>
    public static bool IsNamedIn(string offerText, string skill) => new OfferText(offerText).Names(skill);

    private static bool MatchesText(IReadOnlyList<string?> accepted, string? actual)
    {
        var normalized = EvaluationText.Normalize(actual);
        return accepted.Any(alternative => alternative is null
            ? normalized.Length == 0
            : EvaluationText.ContainsPhrase(normalized, EvaluationText.Normalize(alternative)));
    }

    private static bool MatchesSalary(ExpectedSalary? accepted, OfferExtractionResponse response) =>
        accepted is null
            ? response.SalaryMin is null && response.SalaryMax is null
            : response.SalaryMin == accepted.Min
                && response.SalaryMax == accepted.Max
                && string.Equals(response.SalaryCurrency, accepted.Currency, StringComparison.OrdinalIgnoreCase)
                && string.Equals(response.SalaryPeriod?.ToString(), accepted.Period, StringComparison.Ordinal);

    private static string Describe(IReadOnlyList<string?> accepted) =>
        string.Join(" | ", accepted.Select(value => value ?? "(none)"));

    /// <summary>
    /// Whether the offer names a skill: as a phrase, or with all its words close together ("ASP.NET Core
    /// Web API" in "ASP.NET Core i Web API"), but not words scattered over the offer ("Google Cloud" from
    /// "Google Workspace" and "Azure Cloud").
    /// </summary>
    private sealed class OfferText(string text)
    {
        /// <summary>Other words allowed between the words of a skill name.</summary>
        private const int Gap = 2;

        private readonly string _normalized = EvaluationText.Normalize(text);
        private readonly string[] _words = EvaluationText.Normalize(text).Split(' ');

        public bool Names(string skill)
        {
            var name = EvaluationText.Normalize(skill);
            if (name.Length == 0)
            {
                return false;
            }

            if (EvaluationText.ContainsPhrase(_normalized, name))
            {
                return true;
            }

            var parts = name.Split(' ');
            var span = parts.Length + Gap;
            for (var start = 0; start < _words.Length; start++)
            {
                var window = _words.AsSpan(start, Math.Min(span, _words.Length - start)).ToArray();
                if (Array.IndexOf(window, parts[0]) == 0 && parts.All(window.Contains))
                {
                    return true;
                }
            }

            return false;
        }
    }
}

/// <summary>Text comparison for the evaluation: lower case, words split on spaces and punctuation, trailing full stops dropped.</summary>
public static class EvaluationText
{
    private static readonly char[] Separators =
        [' ', '\t', '\r', '\n', ',', ';', ':', '(', ')', '[', ']', '{', '}', '/', '|', '"', '\'', '!', '?', '–', '—', '·', '•', '*', '’', '„', '”', '“', '…'];

    public static string Normalize(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return string.Empty;
        }

        var words = value.ToLowerInvariant()
            .Split(Separators, StringSplitOptions.RemoveEmptyEntries)
            .Select(word => word.TrimEnd('.', '-').TrimStart('-'))
            .Where(word => word.Length > 0);
        return string.Join(' ', words);
    }

    /// <summary>Whether <paramref name="text"/> contains <paramref name="phrase"/> as whole words (both normalized).</summary>
    public static bool ContainsPhrase(string text, string phrase) =>
        phrase.Length > 0 && $" {text} ".Contains($" {phrase} ", StringComparison.Ordinal);
}
