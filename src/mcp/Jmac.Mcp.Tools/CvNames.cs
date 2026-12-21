using Jmac.Desktop.Core.Cvs;
using Jmac.SharedKernel.Text;
using ModelContextProtocol;

namespace Jmac.Mcp.Tools;

/// <summary>
/// Finds the CV the user means: an id, "main pl" (also in other words), or a name, whatever its case and accents. Never a guess:
/// no match and several matches are answered with the list to choose from.
/// </summary>
internal static class CvNames
{
    private const int MostShown = 30;

    private static readonly char[] Separators = [' ', '\t', '\r', '\n', '-', '_', '(', ')', '"', '\'', '„', '”', ',', '.', ':', '/'];

    private static readonly HashSet<string> Main = new(StringComparer.Ordinal) { "main", "glowne", "glowny", "glowna", "glownego" };

    private static readonly Dictionary<string, string> Languages = new(StringComparer.Ordinal)
    {
        ["pl"] = "pl",
        ["polish"] = "pl",
        ["polski"] = "pl",
        ["polskie"] = "pl",
        ["polsku"] = "pl",
        ["en"] = "en",
        ["english"] = "en",
        ["angielski"] = "en",
        ["angielskie"] = "en",
        ["angielsku"] = "en",
    };

    /// <summary>Words around the name of a main CV that say nothing more.</summary>
    private static readonly HashSet<string> Fillers = new(StringComparer.Ordinal) { "cv", "the", "my", "in", "moje", "w", "po", "jezyku" };

    /// <exception cref="McpException">No CV, or more than one, is meant.</exception>
    public static CvSummary Find(IReadOnlyList<CvSummary> cvs, string? wanted)
    {
        if (string.IsNullOrWhiteSpace(wanted))
        {
            throw NotOne("cv is required: the CV's name, its id, main pl or main en.", cvs);
        }

        if (Guid.TryParse(wanted.Trim(), out var id))
        {
            return cvs.FirstOrDefault(cv => cv.Id == id) ?? throw NotOne("No CV has this id.", cvs);
        }

        var name = Folded(wanted);
        var named = cvs.Where(cv => Folded(cv.Name) == name).ToList();
        var words = SearchText.Fold(wanted).Split(Separators, StringSplitOptions.RemoveEmptyEntries).Where(word => !Fillers.Contains(word)).ToList();
        var isMain = words.Exists(Main.Contains) && words.TrueForAll(word => Main.Contains(word) || Languages.ContainsKey(word));
        if (isMain)
        {
            var languages = words.Where(Languages.ContainsKey).Select(word => Languages[word]).Distinct().ToList();
            named = [.. named.Union(cvs.Where(cv => cv.IsMain && (languages.Count == 0 || languages.Contains(cv.Language))))];
        }

        return named switch
        {
            [var one] => one,
            [] => throw NotOne(
                isMain ? "The user has no main CV in this language (they choose it in the app: My CVs, Make main)." : "No CV has this name.", cvs),
            _ => throw NotOne("More than one CV fits: ask the user which one they mean and call again with its id.", named),
        };
    }

    private static string Folded(string name) => string.Join(' ', SearchText.Fold(name).Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));

    private static McpException NotOne(string why, IReadOnlyList<CvSummary> cvs)
    {
        var shown = cvs.OrderByDescending(cv => cv.IsMain).ThenByDescending(cv => cv.UpdatedAt).Take(MostShown)
            .Select(cv => $"\"{cv.Name}\" ({(cv.IsMain ? "main, " : string.Empty)}{cv.Language}, id {cv.Id})").ToList();
        if (shown.Count == 0)
        {
            return new McpException($"{why} Nothing was changed. The user has no CVs.");
        }

        var more = cvs.Count > MostShown ? "; more in list_cvs" : string.Empty;
        return new McpException($"{why} Nothing was changed. The CVs: {string.Join("; ", shown)}{more}.");
    }
}
