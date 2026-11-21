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

        return await RespondAsync(offer, baseCv, library, selection, extraction.Value, source, cancellationToken);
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

        return await RespondAsync(offer, baseCv, library, selection, extraction: null, new ExtractionSource("external", "external", PromptVersion, Cached: false), cancellationToken);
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

        // An answer naming IDs the library does not have (or rows under the wrong position or project) is
        // rejected with feedback: one more try, and it does not count against the user's quota.
        var answer = await runner.RunAsync<TailoringOutput>(
            AiFeatures.Tailoring, settings, messages, chatOptions, cancellationToken, reject: output =>
            {
                var wrong = Check(output, library);
                return wrong.Count == 0
                    ? null
                    : $"These IDs are not in the library, or a bullet or element is not of its position or project: {TailoringRules.DescribeForRetry(wrong)}. " +
                      "Answer again with the same rules, using only IDs from the library.";
            });
        if (!answer.IsSuccess)
        {
            return answer.Error;
        }

        var (mapped, _) = TailoringRules.FromOutput(answer.Value.Value, library);
        return (TailoringRules.Normalize(mapped, library.Library).Selection, answer.Value);
    }

    /// <summary>The short IDs the model got wrong: unknown ones, and rows proposed under another position or project.</summary>
    private static List<string> Check(TailoringOutput output, TailoringLibrary library)
    {
        var (mapped, unknown) = TailoringRules.FromOutput(output, library);
        var (_, invalid) = TailoringRules.Normalize(mapped, library.Library);
        return unknown
            .Concat(invalid.Select(id => Guid.TryParse(id, out var guid) ? library.ShortId(guid) ?? id : id))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    private async Task<Result<TailoringResponse>> RespondAsync(
        OfferForAi offer, CvForAi? baseCv, TailoringLibrary library, TailoringSelection selection,
        OfferExtractionResponse? extraction, ExtractionSource source, CancellationToken cancellationToken)
    {
        var known = await KnownTechnologiesAsync(library.Library, cancellationToken);
        var warnings = await WarningsAsync(known, selection, cancellationToken);
        var content = CvAssembler.Assemble(baseCv, library, selection);
        return new TailoringResponse(
            offer.Id,
            baseCv?.Id,
            library.Language,
            extraction is null ? null : Match(extraction, known),
            selection,
            JsonSerializer.SerializeToElement(content),
            warnings,
            source);
    }

    /// <summary>
    /// What the profile shows the user knows: its skills, and the technologies named on its positions and
    /// projects. The same set decides the match score and the warnings.
    /// </summary>
    private async Task<HashSet<Guid>> KnownTechnologiesAsync(ProfileLibrarySnapshot library, CancellationToken cancellationToken)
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

        return known;
    }

    /// <summary>
    /// Sentences of the title and summary that name a technology the profile does not have: written text
    /// is the one place a model could add a fact, so the user is asked to check these. The catalogue is
    /// searched once for all sentences.
    /// </summary>
    private async Task<List<TailoringWarning>> WarningsAsync(
        HashSet<Guid> known, TailoringSelection selection, CancellationToken cancellationToken)
    {
        var sentences = new[] { ("title", selection.Title), ("summary", selection.Summary) }
            .Where(field => !string.IsNullOrWhiteSpace(field.Item2))
            .SelectMany(field => Sentences().Split(field.Item2!)
                .Select(sentence => sentence.Trim())
                .Where(sentence => sentence.Length > 0)
                .Select(sentence => (Field: field.Item1, Text: sentence)))
            .ToList();
        if (sentences.Count == 0)
        {
            return [];
        }

        var mentions = await catalog.FindInTextsAsync(sentences.Select(s => s.Text).ToList(), cancellationToken);
        return sentences
            .Select((sentence, index) => (sentence, unknown: mentions[index].Where(m => !known.Contains(m.Id)).Select(m => m.Name).ToList()))
            .Where(pair => pair.unknown.Count > 0)
            .Select(pair => new TailoringWarning(pair.sentence.Field, pair.sentence.Text, pair.unknown))
            .ToList();
    }

    /// <summary>
    /// Required skills count 1, nice-to-have ones 0.5; a skill named twice (two aliases, or required and
    /// nice to have) counts once, as required.
    /// </summary>
    private static MatchResult Match(OfferExtractionResponse extraction, HashSet<Guid> known)
    {
        static string Key(ExtractedSkill skill) => skill.SkillId?.ToString() ?? skill.Name.Trim().ToUpperInvariant();
        static string Name(ExtractedSkill skill) => skill.CatalogName ?? skill.Name;
        bool Has(ExtractedSkill skill) => skill.SkillId is { } id && known.Contains(id);

        var required = extraction.RequiredSkills.DistinctBy(Key).ToList();
        var requiredKeys = required.Select(Key).ToHashSet();
        var optional = extraction.NiceToHaveSkills.DistinctBy(Key).Where(skill => !requiredKeys.Contains(Key(skill))).ToList();

        var weight = required.Count + (0.5 * optional.Count);
        int? score = weight == 0
            ? null
            : (int)Math.Round(100 * (required.Count(Has) + (0.5 * optional.Count(Has))) / weight, MidpointRounding.AwayFromZero);

        return new MatchResult(
            score,
            required.Concat(optional).Where(Has).Select(Name).ToList(),
            required.Where(skill => !Has(skill)).Select(Name).ToList(),
            optional.Where(skill => !Has(skill)).Select(Name).ToList());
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
