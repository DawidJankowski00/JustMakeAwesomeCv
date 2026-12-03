using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Jmac.Modules.Ai.Documents;
using Jmac.Modules.Ai.Features;
using Jmac.Modules.Ai.GitHub;
using Jmac.Modules.Ai.Quotas;
using Jmac.Modules.Ai.Translation;
using Jmac.SharedKernel.Contracts;
using Microsoft.Extensions.AI;

namespace Jmac.Modules.Ai.Providers;

/// <summary>
/// A stand-in model for local development and browser tests: answers from simple text rules, without
/// any network call or API key. Only registered in the Development and Testing environments.
/// </summary>
internal sealed partial class DevelopmentChatClient : IChatClient
{
    private static readonly string[] KnownSkills =
        ["C#", ".NET", "ASP.NET Core", "Java", "Python", "TypeScript", "JavaScript", "React", "Angular", "SQL", "PostgreSQL", "Docker", "Kubernetes", "Azure", "AWS"];

    public Task<ChatResponse> GetResponseAsync(
        IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default)
    {
        if (options?.ResponseFormat is ChatResponseFormatJson { SchemaName: CvTailor.SchemaName })
        {
            return Task.FromResult(Answer(Tailor(messages.First(m => m.Role == ChatRole.User).Text)));
        }

        var text = messages.LastOrDefault(m => m.Role == ChatRole.User)?.Text ?? string.Empty;
        if (options?.ResponseFormat is ChatResponseFormatJson { SchemaName: ProjectDescriber.SchemaName })
        {
            return Task.FromResult(Answer(Project(text)));
        }

        if (options?.ResponseFormat is ChatResponseFormatJson { SchemaName: ProfileDocumentReader.SchemaName })
        {
            return Task.FromResult(Answer(Document(text)));
        }

        if (options?.ResponseFormat is ChatResponseFormatJson { SchemaName: EntryTranslator.SchemaName })
        {
            return Task.FromResult(Answer(Translate(text)));
        }

        var offer = OfferBlock().Match(text) is { Success: true } match ? match.Groups[1].Value : text;
        var lines = offer.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

        var output = new ExtractionOutput(
            Title: lines.FirstOrDefault() is { } first ? first[..Math.Min(first.Length, 120)] : null,
            Company: null,
            Location: null,
            WorkMode: WorkMode(offer),
            Seniority: null,
            ContractTypes: [],
            Salary: null,
            RequiredSkills: KnownSkills.Where(skill => offer.Contains(skill, StringComparison.OrdinalIgnoreCase)).ToList(),
            NiceToHaveSkills: [],
            Responsibilities: [],
            Language: Polish().IsMatch(offer) ? "pl" : "en");

        var json = JsonSerializer.Serialize(output, AiRunner.Json);
        return Task.FromResult(new ChatResponse(new ChatMessage(ChatRole.Assistant, json))
        {
            FinishReason = ChatFinishReason.Stop,
            ModelId = AiProviders.Development,
        });
    }

    public async IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
        IEnumerable<ChatMessage> messages, ChatOptions? options = null, [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        var response = await GetResponseAsync(messages, options, cancellationToken);
        foreach (var update in response.ToChatResponseUpdates())
        {
            yield return update;
        }
    }

    /// <summary>Every text "translated" as it is: the same facts, so the server's checks keep it.</summary>
    private static TranslationOutput Translate(string block)
    {
        var start = block.IndexOf('\n', StringComparison.Ordinal);
        var end = block.LastIndexOf('\n');
        var texts = start >= 0 && end > start ? JsonNode.Parse(block[(start + 1)..end])?.AsArray() : null;
        return new TranslationOutput([.. (texts ?? []).OfType<JsonObject>().Select(t => new TranslationOutputText((string?)t["key"], (string?)t["text"]))]);
    }

    /// <summary>The known technologies written in the document, each quoted as it is written.</summary>
    private static DocumentOutput Document(string block)
    {
        var skills = KnownSkills
            .Select(skill => (Skill: skill, At: block.IndexOf(skill, StringComparison.OrdinalIgnoreCase)))
            .Where(found => found.At >= 0)
            .Select(found => new DocumentEntry(DocumentEntryKinds.Skill, block.Substring(found.At, found.Skill.Length), found.Skill))
            .ToList();
        return new DocumentOutput(Polish().IsMatch(block) ? "pl" : "en", skills);
    }

    private static ChatResponse Answer(object output) =>
        new(new ChatMessage(ChatRole.Assistant, JsonSerializer.Serialize(output, AiRunner.Json)))
        {
            FinishReason = ChatFinishReason.Stop,
            ModelId = AiProviders.Development,
        };

    /// <summary>
    /// A tailoring answer by simple rules from the library block: every position with its first three
    /// bullets, the first two projects with two elements each, skills by category, every certificate.
    /// </summary>
    private static TailoringOutput Tailor(string prompt)
    {
        var library = LibraryBlock().Match(prompt) is { Success: true } match ? JsonNode.Parse(match.Groups[1].Value) : null;
        var skills = library?["skills"]?.AsArray().OfType<JsonObject>().ToList() ?? [];
        var positions = library?["positions"]?.AsArray().OfType<JsonObject>().ToList() ?? [];
        var projects = library?["projects"]?.AsArray().OfType<JsonObject>().ToList() ?? [];
        var certificates = library?["certificates"]?.AsArray().OfType<JsonObject>().ToList() ?? [];
        static string Id(JsonObject node) => node["id"]?.GetValue<string>() ?? string.Empty;
        static List<string> Ids(JsonNode? items, int take) => items?.AsArray().OfType<JsonObject>().Take(take).Select(Id).ToList() ?? [];

        var role = positions.FirstOrDefault()?["role"]?.GetValue<string>();
        var named = skills.Take(3).Select(s => s["name"]?.GetValue<string>()).OfType<string>().ToList();
        return new TailoringOutput(
            Title: role,
            Summary: role is null ? null : $"{role} working with {string.Join(", ", named)}.",
            SkillGroups: skills
                .GroupBy(s => s["category"]?.GetValue<string>() ?? "other")
                .Take(5)
                .Select(group => new TailoringOutputSkillGroup(group.Key, group.Select(Id).ToList()))
                .ToList(),
            Experiences: positions.Select(p => new TailoringOutputExperience(Id(p), Ids(p["bullets"], 3))).ToList(),
            Projects: projects.Take(2).Select(p => new TailoringOutputProject(Id(p), Ids(p["elements"], 2))).ToList(),
            CertificationIds: certificates.Select(Id).ToList(),
            Notes: []);
    }

    /// <summary>A project answer by simple rules: the repository's description, the README's first sentences and known names.</summary>
    private static ProjectOutput Project(string repository)
    {
        var description = RepositoryDescription().Match(repository) is { Success: true } match ? match.Groups[1].Value.Trim() : null;
        var readme = repository.Split("readme:\n", 2).ElementAtOrDefault(1) ?? string.Empty;
        var facts = readme.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Where(line => line.Length is >= 20 and <= 200 && !line.StartsWith('#') && !line.StartsWith('<'))
            .Take(3);
        return new ProjectOutput(
            description,
            description,
            [.. facts.Select(line => new ProjectOutputElement(line, line, ProposedElementKind.Feature, line))],
            [.. KnownSkills.Where(skill => repository.Contains(skill, StringComparison.OrdinalIgnoreCase))]);
    }

    [GeneratedRegex("^description: (?!\\(none\\))(.+)$", RegexOptions.Multiline)]
    private static partial Regex RepositoryDescription();

    [GeneratedRegex("<library>\\n?(.*)\\n?</library>", RegexOptions.Singleline)]
    private static partial Regex LibraryBlock();

    private static ExtractedWorkMode WorkMode(string offer)
    {
        if (Remote().IsMatch(offer))
        {
            return ExtractedWorkMode.Remote;
        }

        return Hybrid().IsMatch(offer) ? ExtractedWorkMode.Hybrid : ExtractedWorkMode.Unknown;
    }

    public object? GetService(Type serviceType, object? serviceKey = null) =>
        serviceKey is null && serviceType.IsInstanceOfType(this) ? this : null;

    public void Dispose()
    {
    }

    [GeneratedRegex("<offer[^>]*>\\n?(.*)\\n?</offer>", RegexOptions.Singleline)]
    private static partial Regex OfferBlock();

    [GeneratedRegex("remote|zdaln", RegexOptions.IgnoreCase)]
    private static partial Regex Remote();

    [GeneratedRegex("hybrid|hybryd", RegexOptions.IgnoreCase)]
    private static partial Regex Hybrid();

    [GeneratedRegex("[ąćęłńóśźż]", RegexOptions.IgnoreCase)]
    private static partial Regex Polish();
}
