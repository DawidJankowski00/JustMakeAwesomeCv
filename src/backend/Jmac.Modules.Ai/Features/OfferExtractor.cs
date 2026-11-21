using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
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
internal sealed partial class OfferExtractor(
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

    private static readonly string Instructions = ReadPrompt("extract-offer.v1.md");

    private static readonly ChatResponseFormat Format = ChatResponseFormat.ForJsonSchema(
        AIJsonUtilities.CreateJsonSchema(typeof(ExtractionOutput), serializerOptions: AiRunner.Json),
        SchemaName,
        "Structured data of one job offer.");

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
        var text = OfferTag().Replace(request.Text, match => match.Value.Replace("<", "< ", StringComparison.Ordinal));
        // The request validator accepts only plain http(s) addresses; anything else is left out here too.
        var url = ExtractOfferRequestValidator.IsHttpUrl(request.Url?.Trim()) && Uri.TryCreate(request.Url!.Trim(), UriKind.Absolute, out var uri)
            ? $" url=\"{uri.AbsoluteUri}\""
            : string.Empty;
        return $"<offer{url}>\n{text.Trim()}\n</offer>";
    }

    private static string Hash(ExtractOfferRequest request)
    {
        var normalized = $"{request.Url?.Trim()}\n{Whitespace().Replace(request.Text, " ").Trim()}";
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
            Text(output.Title, 300),
            Text(output.Company, 200),
            Text(output.Location, 200),
            output.WorkMode is { } mode && Enum.IsDefined(mode) ? mode : ExtractedWorkMode.Unknown,
            Text(output.Seniority, 60),
            List(output.ContractTypes, 10, 60),
            cleanSalary,
            List(output.RequiredSkills, 50, 100),
            List(output.NiceToHaveSkills, 50, 100),
            List(output.Responsibilities, 10, 300),
            Text(output.Language, 5)?.ToLowerInvariant() is { Length: 2 } language && language.All(char.IsAsciiLetterLower) ? language : null);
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

        var contractTypes = output.ContractTypes is { Count: > 0 } types ? Text(string.Join(", ", types), 200) : null;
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

    /// <summary>Plain text: no tags, no control characters, single spaces, at most <paramref name="max"/> characters.</summary>
    private static string? Text(string? value, int max)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        var plain = Whitespace().Replace(Tag().Replace(value, " "), " ").Trim();
        plain = new string(plain.Where(c => !char.IsControl(c)).ToArray());
        if (plain.Length == 0 || string.Equals(plain, "null", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        return plain.Length <= max ? plain : plain[..max].TrimEnd();
    }

    private static List<string> List(IReadOnlyList<string>? values, int maxItems, int maxLength) =>
        (values ?? [])
            .Select(value => Text(value, maxLength))
            .OfType<string>()
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Take(maxItems)
            .ToList();

    private static string ReadPrompt(string name)
    {
        var assembly = typeof(OfferExtractor).Assembly;
        var resource = assembly.GetManifestResourceNames().Single(n => n.EndsWith(name, StringComparison.Ordinal));
        using var stream = assembly.GetManifestResourceStream(resource)!;
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd().Trim();
    }

    [GeneratedRegex(@"\s+")]
    private static partial Regex Whitespace();

    /// <summary>
    /// HTML elements only: "Task&lt;Result&gt;", "IEnumerable&lt;T&gt;" or "&lt;3 years, salary &gt;10k" are text
    /// and stay (everything is shown as plain text anyway; this only keeps markup out of stored data).
    /// </summary>
    [GeneratedRegex(
        @"</?(?:a|abbr|b|big|blockquote|body|br|button|center|code|div|em|font|form|h[1-6]|head|hr|html|i|iframe|img|input|label|li|link|meta|object|ol|p|pre|s|script|small|span|strike|strong|style|sub|sup|svg|table|tbody|td|textarea|th|thead|title|tr|u|ul)(?:s[^<>]{0,200})?/?>",
        RegexOptions.IgnoreCase)]
    private static partial Regex Tag();

    [GeneratedRegex("</?\\s*offer", RegexOptions.IgnoreCase)]
    private static partial Regex OfferTag();
}
