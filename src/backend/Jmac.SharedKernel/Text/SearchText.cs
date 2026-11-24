using System.Globalization;
using System.Text;

namespace Jmac.SharedKernel.Text;

/// <summary>
/// The one rule for matching search text, used by the API's database search and the desktop's in-memory search:
/// lower case without diacritics, so "lodz" finds "Łódź" and "slask" finds "Śląsk" whatever the system language.
/// </summary>
public static class SearchText
{
    /// <summary>Lower-cases <paramref name="value"/> and removes its diacritics (including the Polish ł).</summary>
    public static string Fold(string value)
    {
        ArgumentNullException.ThrowIfNull(value);
        var decomposed = value.Normalize(NormalizationForm.FormD);
        var folded = new StringBuilder(decomposed.Length);
        foreach (var character in decomposed)
        {
            if (CharUnicodeInfo.GetUnicodeCategory(character) == UnicodeCategory.NonSpacingMark)
            {
                continue;
            }

            // Letters with a stroke have no decomposition: map them by hand.
            folded.Append(character switch
            {
                'ł' or 'Ł' => 'l',
                'đ' or 'Đ' => 'd',
                'ø' or 'Ø' => 'o',
                _ => char.ToLowerInvariant(character),
            });
        }

        return folded.ToString().Normalize(NormalizationForm.FormC);
    }

    /// <summary>True when <paramref name="text"/> contains <paramref name="term"/> by the folding rule.</summary>
    public static bool Contains(string? text, string term)
    {
        ArgumentNullException.ThrowIfNull(term);
        return text is not null && Fold(text).Contains(Fold(term), StringComparison.Ordinal);
    }
}
