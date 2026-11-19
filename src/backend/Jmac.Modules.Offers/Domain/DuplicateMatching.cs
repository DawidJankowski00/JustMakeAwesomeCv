using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace Jmac.Modules.Offers.Domain;

/// <summary>
/// Fuzzy matching for "soft" duplicate warnings: the same company with a similar title, e.g. one job
/// published on JustJoinIT and reposted on LinkedIn.
/// </summary>
public static partial class DuplicateMatching
{
    public const double TitleSimilarityThreshold = 0.8;
    public static readonly TimeSpan Window = TimeSpan.FromDays(90);

    /// <summary>Lower-case, accents removed, legal suffixes and punctuation stripped.</summary>
    public static string NormalizeCompany(string company)
    {
        ArgumentNullException.ThrowIfNull(company);
        var text = Fold(company);
        text = LegalSuffix().Replace(text, " ");
        return Collapse(text);
    }

    public static string NormalizeTitle(string title)
    {
        ArgumentNullException.ThrowIfNull(title);
        return Collapse(Fold(title));
    }

    /// <summary>Similarity in [0, 1] based on the Levenshtein distance of normalized titles.</summary>
    public static double TitleSimilarity(string left, string right)
    {
        var a = NormalizeTitle(left);
        var b = NormalizeTitle(right);
        if (a.Length == 0 && b.Length == 0)
        {
            return 1;
        }

        var distance = Levenshtein(a, b);
        return 1 - ((double)distance / Math.Max(a.Length, b.Length));
    }

    private static string Fold(string value)
    {
        var decomposed = value.Replace('ł', 'l').Replace('Ł', 'L').Normalize(NormalizationForm.FormD);
        var builder = new StringBuilder(decomposed.Length);
        foreach (var character in decomposed)
        {
            var category = CharUnicodeInfo.GetUnicodeCategory(character);
            if (category == UnicodeCategory.NonSpacingMark)
            {
                continue;
            }

            builder.Append(char.IsLetterOrDigit(character) || character is '+' or '#' ? char.ToLowerInvariant(character) : ' ');
        }

        return builder.ToString();
    }

    private static string Collapse(string value) => string.Join(' ', value.Split(' ', StringSplitOptions.RemoveEmptyEntries));

    private static int Levenshtein(string a, string b)
    {
        var previous = new int[b.Length + 1];
        var current = new int[b.Length + 1];
        for (var j = 0; j <= b.Length; j++)
        {
            previous[j] = j;
        }

        for (var i = 1; i <= a.Length; i++)
        {
            current[0] = i;
            for (var j = 1; j <= b.Length; j++)
            {
                var cost = a[i - 1] == b[j - 1] ? 0 : 1;
                current[j] = Math.Min(Math.Min(current[j - 1] + 1, previous[j] + 1), previous[j - 1] + cost);
            }

            (previous, current) = (current, previous);
        }

        return previous[b.Length];
    }

    [GeneratedRegex(@"\b(sp\s*z\s*o\s*o|spolka z ograniczona odpowiedzialnoscia|s\s*a|sp\s*k|sp\s*j|ltd|llc|inc|gmbh|corp|corporation|group|poland|polska)\b")]
    private static partial Regex LegalSuffix();
}
