using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Jmac.Modules.Ai.Domain;
using Jmac.Modules.Ai.Persistence;
using Jmac.Modules.Ai.Quotas;
using Jmac.SharedKernel;
using Jmac.SharedKernel.Contracts;
using Jmac.SharedKernel.Results;
using Jmac.SharedKernel.Users;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Options;

namespace Jmac.Modules.Ai.Features;

/// <summary>
/// Reads the fields of an offer from its text with the extraction model. The offer is passed as
/// delimited, untrusted data; the model has no tools and must answer in a strict schema; the answer is
/// cleaned and trimmed to the offer limits; skills are matched to the catalogue. The same input is
/// answered from the cache.
/// </summary>
internal sealed class OfferExtractor(
    AiRunner runner,
    AiDbContext db,
    ISkillCatalog catalog,
    ICurrentUser currentUser,
    IIdGenerator ids,
    IOptionsMonitor<AiOptions> options)
{
    /// <summary>Changes with every prompt or schema change; part of the cache key and the evaluation records.</summary>
    public const string PromptVersion = "extract-offer/v1";

    public const string SchemaName = "offer_extraction";

    private static readonly string Instructions = AiText.ReadPrompt("extract-offer.v1.md");

    private static readonly ChatResponseFormat Format = ChatResponseFormat.ForJsonSchema(
        AIJsonUtilities.CreateJsonSchema(typeof(ExtractionOutput), serializerOptions: AiRunner.Json),
        SchemaName,
        "Structured data of one job offer.");

    /// <summary>The prompt the server would send for this offer, for a model run elsewhere (no model call, no quota).</summary>
    public static ExtractionPrompt Prompt(ExtractOfferRequest request) =>
        new(PromptVersion, Instructions, OfferBlock(request), ((ChatResponseFormatJson)Format).Schema!.Value);

    /// <summary>
    /// Checks an answer made elsewhere with the server's rules: the same cleaning and skill matching as the server's own
    /// answer (no model call, no quota). An answer to another prompt version is refused.
    /// </summary>
    public async Task<Result<OfferExtractionResponse>> ValidateAsync(ValidateExtractionRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (request.PromptVersion != PromptVersion)
        {
            return Error.Validation("ai_prompt_outdated", $"The answer is for {request.PromptVersion}; the current prompt is {PromptVersion}.");
        }

        var model = AiText.Plain(request.Model, 100) ?? "unknown";
        return await ToResponseAsync(Clean(request.Output), new ExtractionSource(request.Provider, model, PromptVersion, Cached: false), cancellationToken);
    }

    /// <summary>The newest stored extraction of this offer text by any model, or null: no model call, no quota.</summary>
    public async Task<OfferExtractionResponse?> CachedAsync(ExtractOfferRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        var hash = Hash(request);
        var cached = await db.Extractions.AsNoTracking()
            .Where(e => e.InputHash == hash && e.PromptVersion == PromptVersion)
            .OrderByDescending(e => e.CreatedAt)
            .Select(e => new { e.Output, e.Provider, e.Model })
            .FirstOrDefaultAsync(cancellationToken);
        if (cached is null || JsonSerializer.Deserialize<ExtractionOutput>(cached.Output, AiRunner.Json) is not { } stored)
        {
            return null;
        }

        var response = await ToResponseAsync(stored, new ExtractionSource(cached.Provider, cached.Model, PromptVersion, Cached: true), cancellationToken);
        return response.IsSuccess ? response.Value : null;
    }

    public async Task<Result<OfferExtractionResponse>> ExtractAsync(ExtractOfferRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        var settings = options.CurrentValue.Extraction;
        var hash = Hash(request);

        var cached = await db.Extractions.AsNoTracking()
            .Where(e => e.InputHash == hash && e.PromptVersion == PromptVersion
                && e.Provider == settings.Provider && e.Model == settings.Model)
            .OrderByDescending(e => e.CreatedAt)
            .Select(e => e.Output)
            .FirstOrDefaultAsync(cancellationToken);
        if (cached is not null && JsonSerializer.Deserialize<ExtractionOutput>(cached, AiRunner.Json) is { } stored)
        {
            return await ToResponseAsync(stored, new ExtractionSource(settings.Provider, settings.Model, PromptVersion, Cached: true), cancellationToken);
        }

        var messages = new List<ChatMessage>
        {
            new(ChatRole.System, Instructions),
            new(ChatRole.User, OfferBlock(request)),
        };
        var chatOptions = new ChatOptions
        {
            ResponseFormat = Format,
            MaxOutputTokens = settings.MaxOutputTokens,
            Temperature = settings.Temperature,
        };
        Providers.GeminiSettings.Apply(chatOptions, settings);

        var answer = await runner.RunAsync<ExtractionOutput>(AiFeatures.Extraction, settings, messages, chatOptions, cancellationToken);
        if (!answer.IsSuccess)
        {
            return answer.Error;
        }

        var output = Clean(answer.Value.Value);
        db.Extractions.Add(new AiExtraction(
            ids.NewId(), currentUser.RequiredUserId, hash, answer.Value.Provider, answer.Value.Model, PromptVersion,
            JsonSerializer.Serialize(output, AiRunner.Json), answer.Value.InputTokens, answer.Value.OutputTokens, answer.Value.DurationMs));
        await db.SaveChangesAsync(cancellationToken);

        return await ToResponseAsync(output, new ExtractionSource(answer.Value.Provider, answer.Value.Model, PromptVersion, Cached: false), cancellationToken);
    }

    /// <summary>
    /// The offer as one delimited block. A closing tag inside the text is broken up, so the text cannot
    /// end the block early and pose as instructions after it.
    /// </summary>
    internal static string OfferBlock(ExtractOfferRequest request)
    {
        var text = AiText.Defuse(request.Text, "offer");
        // The request validator accepts only plain http(s) addresses; anything else is left out here too.
        var url = ExtractOfferRequestValidator.IsHttpUrl(request.Url?.Trim()) && Uri.TryCreate(request.Url!.Trim(), UriKind.Absolute, out var uri)
            ? $" url=\"{uri.AbsoluteUri}\""
            : string.Empty;
        return $"<offer{url}>\n{text.Trim()}\n</offer>";
    }

    private static string Hash(ExtractOfferRequest request)
    {
        var normalized = $"{request.Url?.Trim()}\n{AiText.CollapseWhitespace(request.Text).Trim()}";
        return Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(normalized)));
    }

    /// <summary>Trims every value to the offer limits, drops markup and keeps only sane numbers and codes.</summary>
    private static ExtractionOutput Clean(ExtractionOutput output)
    {
        var salary = output.Salary;
        static decimal? Amount(decimal? value) => value is >= 0 and < 10_000_000 ? decimal.Round(value.Value, 2) : null;
        var min = Amount(salary?.Min);
        var max = Amount(salary?.Max);
        if (min is not null && max is not null && min > max)
        {
            (min, max) = (max, min);
        }

        var currency = salary?.Currency?.Trim().ToUpperInvariant();
        if (currency is not { Length: 3 } || !currency.All(char.IsAsciiLetterUpper))
        {
            currency = null;
        }

        ExtractedSalaryPeriod? period = salary?.Period is { } given && Enum.IsDefined(given) ? given : null;
        var cleanSalary = min is not null || max is not null
            ? new ExtractedSalary(min, max, currency, period, salary?.IsGross)
            : null;

        return new ExtractionOutput(
            AiText.Plain(output.Title, 300),
            AiText.Plain(output.Company, 200),
            AiText.Plain(output.Location, 200),
            output.WorkMode is { } mode && Enum.IsDefined(mode) ? mode : ExtractedWorkMode.Unknown,
            AiText.Plain(output.Seniority, 60),
            List(output.ContractTypes, 10, 60),
            cleanSalary,
            List(output.RequiredSkills, 50, 100),
            List(output.NiceToHaveSkills, 50, 100),
            List(output.Responsibilities, 10, 300),
            AiText.Plain(output.Language, 5)?.ToLowerInvariant() is { Length: 2 } language && language.All(char.IsAsciiLetterLower) ? language : null);
    }

    private async Task<Result<OfferExtractionResponse>> ToResponseAsync(
        ExtractionOutput output, ExtractionSource source, CancellationToken cancellationToken)
    {
        var required = output.RequiredSkills ?? [];
        var optional = output.NiceToHaveSkills ?? [];
        var matches = await catalog.MatchAsync([.. required, .. optional], cancellationToken);
        List<ExtractedSkill> Skills(IEnumerable<string> names) => names
            .Select(name => matches.TryGetValue(name, out var match)
                ? new ExtractedSkill(name, match.Id, match.Name)
                : new ExtractedSkill(name, SkillId: null, CatalogName: null))
            .ToList();

        var contractTypes = output.ContractTypes is { Count: > 0 } types ? AiText.Plain(string.Join(", ", types), 200) : null;
        return new OfferExtractionResponse(
            output.Title,
            output.Company,
            output.Location,
            output.WorkMode ?? ExtractedWorkMode.Unknown,
            output.Seniority,
            contractTypes,
            output.Salary?.Min,
            output.Salary?.Max,
            output.Salary?.Currency,
            output.Salary?.Period,
            output.Salary?.IsGross,
            Skills(required),
            Skills(optional),
            output.Responsibilities ?? [],
            output.Language,
            source);
    }

    private static List<string> List(IReadOnlyList<string>? values, int maxItems, int maxLength) =>
        (values ?? [])
            .Select(value => AiText.Plain(value, maxLength))
            .OfType<string>()
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Take(maxItems)
            .ToList();

}
