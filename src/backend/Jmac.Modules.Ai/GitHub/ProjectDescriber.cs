using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Jmac.Modules.Ai.Domain;
using Jmac.Modules.Ai.Features;
using Jmac.Modules.Ai.Persistence;
using Jmac.Modules.Ai.Quotas;
using Jmac.SharedKernel;
using Jmac.SharedKernel.Contracts;
using Jmac.SharedKernel.Results;
using Jmac.SharedKernel.Users;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Options;

namespace Jmac.Modules.Ai.GitHub;

/// <summary>
/// Proposes a project of the library from a public repository. The repository is delimited, untrusted data; the model has no
/// tools and answers in a strict schema; then the server keeps only what the repository itself states: technologies of the
/// catalogue it names, elements whose passage stands in it, texts without other technologies or numbers. An answer made
/// elsewhere is checked by the same rules. Nothing is saved here.
/// </summary>
internal sealed class ProjectDescriber(
    GitHubClient github,
    AiRunner runner,
    AiDbContext db,
    ISkillCatalog catalog,
    IProfileLibraryReader library,
    ICurrentUser currentUser,
    IIdGenerator ids,
    IOptionsMonitor<AiOptions> options)
{
    /// <summary>Changes with every prompt, schema or rule change; part of the cache key.</summary>
    public const string PromptVersion = "describe-project/v1";

    public const string SchemaName = "project_description";

    public const int MaxElements = 6;
    public const int MaxTechnologies = 20;
    public const int MaxDescriptionLength = 600;
    public const int MaxElementLength = 300;
    public const int MaxEvidenceLength = 300;

    private static readonly string Instructions = AiText.ReadPrompt("describe-project.v1.md");

    private static readonly ChatResponseFormat Format = ChatResponseFormat.ForJsonSchema(
        AIJsonUtilities.CreateJsonSchema(typeof(ProjectOutput), serializerOptions: AiRunner.Json),
        SchemaName,
        "A description of one software repository.");

    public async Task<Result<GitHubRepositoriesResponse>> ListAsync(string account, CancellationToken cancellationToken)
    {
        var list = await github.ListAsync(account, cancellationToken);
        if (!list.IsSuccess)
        {
            return list.Error;
        }

        var projects = await ProjectsAsync(cancellationToken);
        return new GitHubRepositoriesResponse(list.Value.Account, [.. list.Value.Repositories.Select(r => ToResponse(r, projects))], list.Value.Truncated);
    }

    /// <summary>The project without AI: name, link and the technologies the repository lists.</summary>
    public async Task<Result<GitHubProjectDraft>> DraftAsync(string account, string name, CancellationToken cancellationToken)
    {
        var snapshot = await github.GetAsync(account, name, cancellationToken);
        if (!snapshot.IsSuccess)
        {
            return snapshot.Error;
        }

        var facts = await RepositoryFacts.CreateAsync(snapshot.Value, catalog, cancellationToken);
        return new GitHubProjectDraft(
            ToResponse(snapshot.Value.Repository, await ProjectsAsync(cancellationToken)),
            [.. facts.Technologies.Take(MaxTechnologies)],
            snapshot.Value.Readme is not null);
    }

    /// <summary>The prompt for a model run elsewhere (no model call, no quota).</summary>
    public async Task<Result<ExtractionPrompt>> PromptAsync(string account, string name, CancellationToken cancellationToken)
    {
        var snapshot = await github.GetAsync(account, name, cancellationToken);
        return snapshot.IsSuccess
            ? new ExtractionPrompt(PromptVersion, Instructions, Block(snapshot.Value), ((ChatResponseFormatJson)Format).Schema!.Value)
            : snapshot.Error;
    }

    /// <summary>Checks an answer made elsewhere against the repository as the server itself reads it.</summary>
    public async Task<Result<ProjectProposal>> ValidateAsync(string account, string name, ValidateProjectRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (request.PromptVersion != PromptVersion)
        {
            return Error.Validation("ai_prompt_outdated", $"The answer is for {request.PromptVersion}; the current prompt is {PromptVersion}.");
        }

        var snapshot = await github.GetAsync(account, name, cancellationToken);
        if (!snapshot.IsSuccess)
        {
            return snapshot.Error;
        }

        var model = AiText.Plain(request.Model, 100) ?? "unknown";
        return await CheckAsync(snapshot.Value, request.Output, new ExtractionSource(request.Provider, model, PromptVersion, Cached: false), cancellationToken);
    }

    public async Task<Result<ProjectProposal>> DescribeAsync(string account, string name, CancellationToken cancellationToken)
    {
        var read = await github.GetAsync(account, name, cancellationToken);
        if (!read.IsSuccess)
        {
            return read.Error;
        }

        var snapshot = read.Value;
        var settings = options.CurrentValue.Projects;
        var block = Block(snapshot);
        var hash = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(block)));
        var cached = await db.Extractions.AsNoTracking()
            .Where(e => e.InputHash == hash && e.PromptVersion == PromptVersion && e.Provider == settings.Provider && e.Model == settings.Model)
            .OrderByDescending(e => e.CreatedAt)
            .Select(e => e.Output)
            .FirstOrDefaultAsync(cancellationToken);
        if (cached is not null && JsonSerializer.Deserialize<ProjectOutput>(cached, AiRunner.Json) is { } stored)
        {
            return await CheckAsync(snapshot, stored, new ExtractionSource(settings.Provider, settings.Model, PromptVersion, Cached: true), cancellationToken);
        }

        var messages = new List<ChatMessage> { new(ChatRole.System, Instructions), new(ChatRole.User, block) };
        var chatOptions = new ChatOptions { ResponseFormat = Format, MaxOutputTokens = settings.MaxOutputTokens, Temperature = settings.Temperature };
        Providers.GeminiSettings.Apply(chatOptions, settings);
        var answer = await runner.RunAsync<ProjectOutput>(AiFeatures.Projects, settings, messages, chatOptions, cancellationToken);
        if (!answer.IsSuccess)
        {
            return answer.Error;
        }

        var output = Bound(answer.Value.Value);
        db.Extractions.Add(new AiExtraction(
            ids.NewId(), currentUser.RequiredUserId, hash, answer.Value.Provider, answer.Value.Model, PromptVersion,
            JsonSerializer.Serialize(output, AiRunner.Json), answer.Value.InputTokens, answer.Value.OutputTokens, answer.Value.DurationMs));
        await db.SaveChangesAsync(cancellationToken);
        return await CheckAsync(snapshot, output, new ExtractionSource(answer.Value.Provider, answer.Value.Model, PromptVersion, Cached: false), cancellationToken);
    }

    /// <summary>The repository as one delimited block that its own text cannot close.</summary>
    internal static string Block(GitHubSnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        var repository = snapshot.Repository;
        var text = new StringBuilder();
        text.Append("name: ").Append(repository.Name).Append('\n');
        text.Append("description: ").Append(repository.Description ?? "(none)").Append('\n');
        text.Append("languages: ").Append(snapshot.Languages.Count > 0 ? string.Join(", ", snapshot.Languages) : "(none)").Append('\n');
        text.Append("topics: ").Append(repository.Topics.Count > 0 ? string.Join(", ", repository.Topics) : "(none)").Append('\n');
        text.Append("readme:\n").Append(snapshot.Readme?.Trim() ?? "(none)");
        return $"<repository>\n{AiText.Defuse(text.ToString(), "repository")}\n</repository>";
    }

    /// <summary>Keeps what the repository itself states and lists what was left out.</summary>
    private async Task<Result<ProjectProposal>> CheckAsync(
        GitHubSnapshot snapshot, ProjectOutput answer, ExtractionSource source, CancellationToken cancellationToken)
    {
        var output = Bound(answer);
        var facts = await RepositoryFacts.CreateAsync(snapshot, catalog, cancellationToken);
        var warnings = new List<ProposalWarning>();

        var elements = output.Elements ?? [];
        var texts = new List<string> { output.DescriptionPl ?? string.Empty, output.DescriptionEn ?? string.Empty };
        texts.AddRange(elements.Select(e => $"{e.TextPl}\n{e.TextEn}"));
        var named = await catalog.FindInTextsAsync(texts, cancellationToken);
        bool Grounded(int text) => named[text].All(match => facts.Technology(match.Id) is not null)
            && !facts.HasUnknownNumber(texts[text])
            && !RepositoryFacts.IsAboutAPerson(texts[text]);

        string? Description(int index)
        {
            if (texts[index].Length == 0)
            {
                return null;
            }

            if (Grounded(index))
            {
                return texts[index];
            }

            warnings.Add(new ProposalWarning(ProposalWarning.Description, texts[index]));
            return null;
        }

        var descriptionPl = Description(0);
        var descriptionEn = Description(1);

        var kept = new List<ProposedElement>();
        for (var i = 0; i < elements.Count; i++)
        {
            var element = elements[i];
            if (facts.Find(element.Evidence) is { } where && Grounded(i + 2))
            {
                kept.Add(new ProposedElement(element.TextPl, element.TextEn, element.Kind ?? ProposedElementKind.Feature, where, element.Evidence!));
            }
            else
            {
                warnings.Add(new ProposalWarning(ProposalWarning.Element, element.TextEn ?? element.TextPl!));
            }
        }

        var names = output.Technologies ?? [];
        var matches = await catalog.MatchAsync([.. names], cancellationToken);
        var technologies = new Dictionary<Guid, RepositoryTechnology>();
        foreach (var name in names)
        {
            // Only technologies of the catalogue that the repository names.
            var match = matches.GetValueOrDefault(name);
            if (match is not null && facts.Technology(match.Id) is { } technology)
            {
                technologies.TryAdd(technology.SkillId, technology);
            }
            else
            {
                var unknown = match is null && facts.Names(name);
                warnings.Add(new ProposalWarning(unknown ? ProposalWarning.UnknownTechnology : ProposalWarning.Technology, name));
            }
        }

        return new ProjectProposal(
            ToResponse(snapshot.Repository, await ProjectsAsync(cancellationToken)),
            descriptionPl,
            descriptionEn,
            kept,
            [.. technologies.Values],
            warnings,
            snapshot.ReadmeTruncated,
            source);
    }

    /// <summary>Plain text within the limits; rows without a text are left out.</summary>
    private static ProjectOutput Bound(ProjectOutput output) => new(
        AiText.Plain(output.DescriptionPl, MaxDescriptionLength),
        AiText.Plain(output.DescriptionEn, MaxDescriptionLength),
        [.. (output.Elements ?? [])
            .OfType<ProjectOutputElement>()
            .Select(e => new ProjectOutputElement(
                AiText.Plain(e.TextPl, MaxElementLength),
                AiText.Plain(e.TextEn, MaxElementLength),
                e.Kind is { } kind && Enum.IsDefined(kind) ? kind : ProposedElementKind.Feature,
                AiText.Plain(e.Evidence, MaxEvidenceLength)))
            .Where(e => e.TextPl is not null || e.TextEn is not null)
            .Take(MaxElements)],
        [.. (output.Technologies ?? [])
            .Select(name => AiText.Plain(name, 100))
            .OfType<string>()
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Take(MaxTechnologies)]);

    /// <summary>The library projects by the repository their link points to.</summary>
    private async Task<IReadOnlyDictionary<string, Guid>> ProjectsAsync(CancellationToken cancellationToken)
    {
        var projects = new Dictionary<string, Guid>(StringComparer.Ordinal);
        foreach (var project in (await library.LoadAsync(cancellationToken)).Projects)
        {
            if (GitHubNames.FromLink(project.Link) is { } repository)
            {
                projects.TryAdd(repository, project.Id);
            }
        }

        return projects;
    }

    private static GitHubRepositoryResponse ToResponse(GitHubRepository r, IReadOnlyDictionary<string, Guid> projects) => new(
        r.Account, r.Name, r.Url, r.Description, r.Language, r.Topics, r.Stars, r.IsFork, r.IsArchived, r.CreatedAt, r.PushedAt,
        projects.TryGetValue($"{r.Account}/{r.Name}".ToLowerInvariant(), out var project) ? project : null);
}
