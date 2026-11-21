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
/// Tailors a CV to an offer. The model sees the profile library with short IDs and the offer as
/// untrusted data, and answers with a selection of IDs plus a summary; the server checks every ID
/// (one retry with feedback when the model names an ID the library does not have), flags summary
/// sentences that name a technology outside the profile, and assembles the CV on the base CV. The
/// match score needs no model: it compares the offer's extracted skills with the profile.
/// </summary>
internal sealed partial class CvTailor(
    AiRunner runner,
    OfferExtractor extractor,
    AiDbContext db,
    IOfferReader offers,
    ICvReader cvs,
    IProfileLibraryReader profile,
    ISkillCatalog catalog,
    ICurrentUser currentUser,
    IIdGenerator ids,
    IOptionsMonitor<AiOptions> options)
{
    /// <summary>Changes with every prompt or schema change; part of the cache key.</summary>
    public const string PromptVersion = "tailor-cv/v1";

    public const string SchemaName = "cv_tailoring";

    private static readonly string Instructions = AiText.ReadPrompt("tailor-cv.v1.md");

    private static readonly ChatResponseFormat Format = ChatResponseFormat.ForJsonSchema(
        AIJsonUtilities.CreateJsonSchema(typeof(TailoringOutput), serializerOptions: AiRunner.Json),
        SchemaName,
        "Facts chosen from the profile library for a CV tailored to the offer.");

    public async Task<Result<TailoringResponse>> TailorAsync(Guid offerId, TailorCvRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        var context = await LoadAsync(offerId, request.BaseCvId, request.Language, cancellationToken);
        if (!context.IsSuccess)
        {
            return context.Error;
        }

        var (offer, library, baseCv) = context.Value;
        var extraction = await extractor.ExtractAsync(new ExtractOfferRequest(OfferText(offer), ValidUrl(offer.SourceUrl)), cancellationToken);
        if (!extraction.IsSuccess)
        {
            return extraction.Error;
        }

        var settings = options.CurrentValue.Tailoring;
        var offerBlock = $"<offer>\n{AiText.Defuse(OfferText(offer), "offer")}\n</offer>";
        var prompt = $"CV language: {library.Language}\n<library>\n{AiText.Defuse(library.Json, "library")}\n</library>\n{offerBlock}";
        var hash = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(prompt)));

        var cached = await db.Tailorings.AsNoTracking()
            .Where(t => t.OfferId == offerId && t.InputHash == hash && t.PromptVersion == PromptVersion
                && t.Provider == settings.Provider && t.Model == settings.Model)
            .OrderByDescending(t => t.CreatedAt)
            .Select(t => t.Selection)
            .FirstOrDefaultAsync(cancellationToken);

        TailoringSelection selection;
        ExtractionSource source;
        if (cached is not null && JsonSerializer.Deserialize<TailoringSelection>(cached, AiRunner.Json) is { } stored)
        {
            selection = TailoringRules.Normalize(stored, library.Library).Selection;
            source = new ExtractionSource(settings.Provider, settings.Model, PromptVersion, Cached: true);
        }
        else
        {
            var proposed = await ProposeAsync(settings, library, prompt, cancellationToken);
            if (!proposed.IsSuccess)
            {
                return proposed.Error;
            }

            var (chosen, answer) = proposed.Value;
            selection = chosen;
            source = new ExtractionSource(answer.Provider, answer.Model, PromptVersion, Cached: false);
            db.Tailorings.Add(new AiTailoring(
                ids.NewId(), currentUser.RequiredUserId, offerId, hash, answer.Provider, answer.Model, PromptVersion,
                JsonSerializer.Serialize(selection, AiRunner.Json), answer.InputTokens, answer.OutputTokens, answer.DurationMs));
            await db.SaveChangesAsync(cancellationToken);
        }

        return await RespondAsync(offer, baseCv, library, selection, Match(extraction.Value, library.Library), source, cancellationToken);
    }

    /// <summary>A proposal made elsewhere (e.g. Claude Code on the user's computer): the same checks, no model call, no quota.</summary>
    public async Task<Result<TailoringResponse>> ValidateAsync(Guid offerId, ValidateTailoringRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        var context = await LoadAsync(offerId, request.BaseCvId, request.Language, cancellationToken);
        if (!context.IsSuccess)
        {
            return context.Error;
        }

        var (offer, library, baseCv) = context.Value;
        var (selection, invalid) = TailoringRules.Normalize(request.Selection, library.Library);
        if (invalid.Count > 0)
        {
            return new Error(
                "tailoring_invalid_ids",
                "The proposal names facts that are not in the profile library (or not of their position or project).",
                ErrorType.Validation,
                new Dictionary<string, object?> { ["invalidIds"] = invalid.Distinct().ToList() });
        }

        return await RespondAsync(offer, baseCv, library, selection, match: null, new ExtractionSource("external", "external", PromptVersion, Cached: false), cancellationToken);
    }

    private async Task<Result<(OfferForAi Offer, TailoringLibrary Library, CvForAi? BaseCv)>> LoadAsync(
        Guid offerId, Guid? baseCvId, string? language, CancellationToken cancellationToken)
    {
        var offer = await offers.GetAsync(offerId, cancellationToken);
        if (offer is null)
        {
            return Error.NotFound("offer_not_found", $"The offer {offerId} was not found.");
        }

        var facts = await profile.LoadAsync(cancellationToken);
        if (facts.Experiences.Count == 0 && facts.Projects.Count == 0 && facts.Skills.Count == 0)
        {
            return Error.Unprocessable("profile_empty", "The profile library is empty: add experience, projects or skills first.");
        }

        var requested = language ?? (offer.CvLanguage is "pl" or "en" ? offer.CvLanguage : null);
        var baseCv = await cvs.GetAsync(baseCvId, requested ?? "pl", cancellationToken);
        if (baseCvId is not null && baseCv is null)
        {
            return Error.NotFound("cv_not_found", $"The CV {baseCvId} was not found.");
        }

        var cvLanguage = requested ?? baseCv?.Language ?? "pl";
        return (offer, TailoringLibrary.Create(facts, cvLanguage), baseCv);
    }

    /// <summary>One model call, and one more with feedback when it names IDs the library does not have.</summary>
    private async Task<Result<(TailoringSelection Selection, AiAnswer<TailoringOutput> Answer)>> ProposeAsync(
        AiFeatureOptions settings, TailoringLibrary library, string userMessage, CancellationToken cancellationToken)
    {
        var messages = new List<ChatMessage> { new(ChatRole.System, Instructions), new(ChatRole.User, userMessage) };
        var chatOptions = new ChatOptions { ResponseFormat = Format, MaxOutputTokens = settings.MaxOutputTokens, Temperature = settings.Temperature };
        Providers.GeminiSettings.Apply(chatOptions, settings);

        for (var attempt = 1; attempt <= 2; attempt++)
        {
            var answer = await runner.RunAsync<TailoringOutput>(AiFeatures.Tailoring, settings, messages, chatOptions, cancellationToken);
            if (!answer.IsSuccess)
            {
                return answer.Error;
            }

            var (mapped, unknown) = TailoringRules.FromOutput(answer.Value.Value, library);
            var (selection, invalid) = TailoringRules.Normalize(mapped, library.Library);
            var wrong = unknown.Concat(invalid).Distinct().ToList();
            if (wrong.Count == 0)
            {
                return (selection, answer.Value);
            }

            if (attempt >= 2)
            {
                return AiErrors.InvalidResponse;
            }

            messages.Add(new ChatMessage(ChatRole.Assistant, JsonSerializer.Serialize(answer.Value.Value, AiRunner.Json)));
            messages.Add(new ChatMessage(
                ChatRole.User,
                $"These IDs are not in the library, or a bullet or element is not of its position or project: {string.Join(", ", wrong)}. " +
                "Answer again with the same rules, using only IDs from the library."));
        }

        return AiErrors.InvalidResponse;
    }

    private async Task<Result<TailoringResponse>> RespondAsync(
        OfferForAi offer, CvForAi? baseCv, TailoringLibrary library, TailoringSelection selection, MatchResult? match,
        ExtractionSource source, CancellationToken cancellationToken)
    {
        var warnings = await WarningsAsync(library.Library, selection, cancellationToken);
        var content = CvAssembler.Assemble(baseCv, library, selection);
        return new TailoringResponse(
            offer.Id,
            baseCv?.Id,
            library.Language,
            match,
            selection,
            JsonSerializer.SerializeToElement(content),
            warnings,
            source);
    }

    /// <summary>
    /// Sentences of the title and summary that name a technology the profile does not have (neither a skill
    /// nor in the technologies of a position or project): written text is the one place a model could add
    /// a fact, so the user is asked to check these.
    /// </summary>
    private async Task<List<TailoringWarning>> WarningsAsync(
        ProfileLibrarySnapshot library, TailoringSelection selection, CancellationToken cancellationToken)
    {
        var techNames = library.Experiences.Select(e => e.Tech).Concat(library.Projects.Select(p => p.Tech))
            .Where(tech => !string.IsNullOrWhiteSpace(tech))
            .SelectMany(tech => TechSeparators().Split(tech!))
            .Select(name => name.Trim())
            .Where(name => name.Length > 0)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
        var known = library.Skills.Select(s => s.SkillId).ToHashSet();
        foreach (var match in (await catalog.MatchAsync(techNames, cancellationToken)).Values)
        {
            known.Add(match.Id);
        }

        var warnings = new List<TailoringWarning>();
        foreach (var (field, text) in new[] { ("title", selection.Title), ("summary", selection.Summary) })
        {
            if (string.IsNullOrWhiteSpace(text))
            {
                continue;
            }

            foreach (var sentence in Sentences().Split(text).Where(s => s.Trim().Length > 0))
            {
                var unknown = (await catalog.FindInTextAsync(sentence, cancellationToken))
                    .Where(mention => !known.Contains(mention.Id))
                    .Select(mention => mention.Name)
                    .ToList();
                if (unknown.Count > 0)
                {
                    warnings.Add(new TailoringWarning(field, sentence.Trim(), unknown));
                }
            }
        }

        return warnings;
    }

    private static MatchResult Match(OfferExtractionResponse extraction, ProfileLibrarySnapshot library)
    {
        var mine = library.Skills.Select(s => s.SkillId).ToHashSet();
        bool Has(ExtractedSkill skill) => skill.SkillId is { } id && mine.Contains(id);
        static string Name(ExtractedSkill skill) => skill.CatalogName ?? skill.Name;

        var required = extraction.RequiredSkills;
        var optional = extraction.NiceToHaveSkills;
        var weight = required.Count + (0.5 * optional.Count);
        int? score = weight == 0
            ? null
            : (int)Math.Round(100 * (required.Count(Has) + (0.5 * optional.Count(Has))) / weight, MidpointRounding.AwayFromZero);

        return new MatchResult(
            score,
            required.Concat(optional).Where(Has).Select(Name).Distinct(StringComparer.OrdinalIgnoreCase).ToList(),
            required.Where(skill => !Has(skill)).Select(Name).Distinct(StringComparer.OrdinalIgnoreCase).ToList(),
            optional.Where(skill => !Has(skill)).Select(Name).Distinct(StringComparer.OrdinalIgnoreCase).ToList());
    }

    /// <summary>The offer for the model: its title and company, then the description.</summary>
    private static string OfferText(OfferForAi offer)
    {
        var text = string.IsNullOrWhiteSpace(offer.Description)
            ? $"{offer.Title}\n{offer.Company}"
            : $"{offer.Title}\n{offer.Company}\n\n{offer.Description.Trim()}";
        return text.Length <= ExtractOfferRequestValidator.MaxTextLength ? text : text[..ExtractOfferRequestValidator.MaxTextLength];
    }

    private static string? ValidUrl(string? url) => ExtractOfferRequestValidator.IsHttpUrl(url) ? url : null;

    [GeneratedRegex(@"[,;/|]|\s+and\s+|\s+i\s+")]
    private static partial Regex TechSeparators();

    /// <summary>Sentence ends: a full stop, question or exclamation mark followed by white space (".NET" stays whole).</summary>
    [GeneratedRegex(@"(?<=[.!?])\s+")]
    private static partial Regex Sentences();
}
