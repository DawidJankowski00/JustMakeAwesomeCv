using System.Text.RegularExpressions;
using Jmac.Modules.Ai.Features;
using Jmac.SharedKernel.Contracts;

namespace Jmac.Modules.Ai.GitHub;

/// <summary>
/// What a repository says about itself, to check a proposal against: the catalogue technologies it names and where, its
/// numbers and its passages. The same for an answer of the server's model and for one made elsewhere.
/// </summary>
internal sealed partial class RepositoryFacts
{
    private const int MinEvidenceWords = 3;

    private readonly Dictionary<Guid, RepositoryTechnology> _technologies = [];
    private readonly List<(RepositorySource Source, string Words)> _passages = [];
    private readonly HashSet<string> _numbers = new(StringComparer.Ordinal);

    private RepositoryFacts()
    {
    }

    /// <summary>Found in the languages, the topics and the description (a README also names what a project is compared with).</summary>
    public IReadOnlyList<RepositoryTechnology> Technologies => [.. _technologies.Values.Where(t => t.Source != RepositorySource.Readme)];

    public static async Task<RepositoryFacts> CreateAsync(GitHubSnapshot snapshot, ISkillCatalog catalog, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        var facts = new RepositoryFacts();
        var repository = snapshot.Repository;

        var languages = snapshot.Languages.Count > 0 ? snapshot.Languages : [.. new[] { repository.Language }.OfType<string>()];

        // "aspnet-core" is written with a space in the catalogue's aliases.
        var topics = repository.Topics.SelectMany(topic => new[] { topic, topic.Replace('-', ' ') }).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        var matches = await catalog.MatchAsync([.. languages, .. topics], cancellationToken);
        facts.Add(languages.Select(name => matches.GetValueOrDefault(name)), RepositorySource.Languages);
        facts.Add(topics.Select(name => matches.GetValueOrDefault(name)), RepositorySource.Topics);

        var found = await catalog.FindInTextsAsync([repository.Description ?? string.Empty, snapshot.Readme ?? string.Empty], cancellationToken);
        facts.Add(found[0], RepositorySource.Description);
        facts.Add(found[1], RepositorySource.Readme);

        facts.AddPassage(RepositorySource.Description, repository.Description);
        facts.AddPassage(RepositorySource.Readme, snapshot.Readme);
        facts.AddPassage(RepositorySource.Topics, string.Join(' ', repository.Topics));
        facts.AddPassage(RepositorySource.Languages, string.Join(' ', languages));
        foreach (var text in new[] { repository.Name, repository.Description, snapshot.Readme, string.Join(' ', repository.Topics), string.Join(' ', languages) })
        {
            facts._numbers.UnionWith(Numbers(text));
        }

        return facts;
    }

    public RepositoryTechnology? Technology(Guid skillId) => _technologies.GetValueOrDefault(skillId);

    /// <summary>Where the passage stands, compared by its words (Markdown and line breaks do not matter); null when it does not.</summary>
    public RepositorySource? Find(string? evidence)
    {
        var words = Words(evidence);
        if (words.Split(' ', StringSplitOptions.RemoveEmptyEntries).Length < MinEvidenceWords)
        {
            return null;
        }

        foreach (var (source, passage) in _passages)
        {
            if ($" {passage} ".Contains($" {words} ", StringComparison.Ordinal))
            {
                return source;
            }
        }

        return null;
    }

    /// <summary>The name stands in the repository as whole words.</summary>
    public bool Names(string name)
    {
        var words = Words(name);
        return words.Length > 0 && _passages.Exists(p => $" {p.Words} ".Contains($" {words} ", StringComparison.Ordinal));
    }

    /// <summary>A number in the text that the repository does not have.</summary>
    public bool HasUnknownNumber(string? text) => Numbers(text).Any(number => !_numbers.Contains(number));

    /// <summary>The text speaks of a person's work (a role, a team, a first person): a repository cannot prove that.</summary>
    public static bool IsAboutAPerson(string? text) => Person().IsMatch(text ?? string.Empty);

    private void Add(IEnumerable<CatalogSkillMatch?> matches, RepositorySource source)
    {
        foreach (var match in matches.OfType<CatalogSkillMatch>())
        {
            _technologies.TryAdd(match.Id, new RepositoryTechnology(match.Id, match.Name, source));
        }
    }

    private void AddPassage(RepositorySource source, string? text)
    {
        var words = Words(text);
        if (words.Length > 0)
        {
            _passages.Add((source, words));
        }
    }

    private static IEnumerable<string> Numbers(string? text) => Number().Matches(text ?? string.Empty).Select(match => match.Value);

    /// <summary>Letters and digits only, lower case, with single spaces.</summary>
    private static string Words(string? text) => NotWord().Replace(AiText.CollapseWhitespace(text ?? string.Empty).ToLowerInvariant(), " ").Trim();

    [GeneratedRegex("[^\\p{L}\\p{N}]+")]
    private static partial Regex NotWord();

    [GeneratedRegex(
        @"\bI\b(?!/)|\b(?i:I'm|I've|my|we|our|led|responsible\s+for|team\s+of|years\s+of\s+experience|the\s+(?:owner|author)|autor\w*|właściciel\w*|kierowa\w+|prowadził\w*|odpowiada\w*\s+za|lat\s+doświadczenia|mój|moja|moje|nasz\w*|\p{L}+(?:łem|łam|liśmy|łyśmy))\b",
        RegexOptions.CultureInvariant)]
    private static partial Regex Person();

    [GeneratedRegex("\\p{Nd}+")]
    private static partial Regex Number();
}
