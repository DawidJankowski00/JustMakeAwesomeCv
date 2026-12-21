using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using Jmac.SharedKernel.Contracts;
using Jmac.SharedKernel.Results;

namespace Jmac.Modules.Ai.Features;

/// <summary>A complete CV made at once of a choice of profile facts made outside the app, with or without an offer.</summary>
internal sealed partial class CvTailor
{
    /// <summary>The most generated CVs in <see cref="GeneratedWindow"/> (text in an offer could talk an assistant into many).</summary>
    public const int MaxGenerated = 20;

    public static readonly TimeSpan GeneratedWindow = TimeSpan.FromHours(1);

    private const int MaxNameLength = 200;

    /// <summary>
    /// Saves the choice as a new CV. The same strict checks as a draft: facts outside the profile, more than one page and
    /// technologies the profile does not have are refused with the reason, and nothing is saved. Everything the profile does
    /// not hold comes from the base CV, so there has to be one. An offer without a chosen CV gets the new one; a CV the user
    /// chose before stays chosen.
    /// </summary>
    public async Task<Result<GeneratedCvResponse>> GenerateAsync(Guid? offerId, GenerateCvRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        OfferForAi? offer = null;
        if (offerId is { } id && (offer = await offers.GetAsync(id, cancellationToken)) is null)
        {
            return OfferNotFound(id);
        }

        var loaded = await LoadFactsAsync(offer, request.BaseCvId, request.Language, cancellationToken);
        if (!loaded.IsSuccess)
        {
            return loaded.Error;
        }

        // No language asked for anywhere: the main CV that is there decides it.
        if (loaded.Value.BaseCv is null && request is { BaseCvId: null, Language: null } && offer?.CvLanguage is not ("pl" or "en"))
        {
            loaded = await LoadFactsAsync(offer, null, "en", cancellationToken);
        }

        var (library, baseCv) = loaded.Value;
        if (baseCv is null)
        {
            return Error.Unprocessable(
                "cv_base_missing",
                $"There is no main CV in '{library.Language}' to take the personal data and the template from: choose a main CV in the app, or name a base CV.");
        }

        var checkedSelection = CheckStrictly(request.Selection, library);
        if (!checkedSelection.IsSuccess)
        {
            return checkedSelection.Error;
        }

        var selection = checkedSelection.Value;
        if (selection.Experiences.Count == 0 && selection.Projects.Count == 0 && selection.SkillGroups.Count == 0)
        {
            return Error.Validation("cv_selection_empty", "Choose at least one position, project or group of skills.");
        }

        var known = await technologies.KnownAsync(library.Library, cancellationToken);
        var warnings = await WarningsAsync(known, selection, cancellationToken);
        if (warnings.Count > 0)
        {
            return UnknownTechnologies(warnings);
        }

        var extraction = offer is null
            ? null
            : await extractor.CachedAsync(new ExtractOfferRequest(OfferText(offer), ValidUrl(offer.SourceUrl)), cancellationToken);
        var content = CvAssembler.Assemble(baseCv, library, selection);

        // Counted and saved by one request at a time, so many at once do not pass the limit.
        using var userLock = await userLocks.AcquireAsync(currentUser.RequiredUserId, cancellationToken);
        if (await generated.CountSinceAsync(time.GetUtcNow() - GeneratedWindow, cancellationToken) >= MaxGenerated)
        {
            return Error.TooManyRequests(
                "generated_cvs_limit", $"{MaxGenerated} CVs were generated within an hour: try again later.", GeneratedWindow);
        }

        var saved = await generated.SaveAsync(
            Name(request.Name, content, offer), JsonSerializer.SerializeToElement(content), offer?.Id, cancellationToken);
        if (!saved.IsSuccess)
        {
            return saved.Error;
        }

        var cv = saved.Value;
        bool? chosen = offer is null ? null : await offerCvs.ChooseWhenNoneAsync(offer.Id, cv.Id, cancellationToken);
        var match = extraction is null ? null : Match(extraction, known);
        return new GeneratedCvResponse(cv.Id, cv.Name, cv.Language, baseCv.Id, offer?.Id, cv.CreatedAt, match, chosen);
    }

    /// <summary>The caller's name, or the CV's headline (else the offer's title) with the date on this computer.</summary>
    private string Name(string? asked, JsonObject content, OfferForAi? offer)
    {
        if (AiText.Plain(asked, MaxNameLength) is { } name)
        {
            return name;
        }

        var date = time.GetLocalNow().ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        var headline = content["personal"] is JsonObject personal && personal["title"] is JsonValue value && value.TryGetValue(out string? text) ? text : null;
        var title = AiText.Plain(headline, MaxNameLength - date.Length - 1) ?? AiText.Plain(offer?.Title, MaxNameLength - date.Length - 1) ?? "CV";
        return $"{title} {date}";
    }

    /// <summary>The checks of a proposal made outside the app: refused with the reason, never trimmed.</summary>
    private static Result<TailoringSelection> CheckStrictly(TailoringSelection proposal, TailoringLibrary library)
    {
        var tooLong = TailoringRules.TooLong(proposal);
        if (tooLong.Count > 0)
        {
            return new Error(
                "tailoring_too_long",
                "The CV would be longer than one page: choose fewer facts.",
                ErrorType.Validation,
                new Dictionary<string, object?> { ["limits"] = tooLong });
        }

        var (selection, invalid) = TailoringRules.Normalize(proposal, library.Library);
        return invalid.Count > 0 ? InvalidIds(invalid) : selection;
    }

    private static Error InvalidIds(IEnumerable<string> invalid) => new(
        "tailoring_invalid_ids",
        "The proposal names facts that are not in the profile library (or not of their position or project).",
        ErrorType.Validation,
        new Dictionary<string, object?> { ["invalidIds"] = invalid.Distinct().ToList() });

    private static Error UnknownTechnologies(IEnumerable<TailoringWarning> warnings) => new(
        "tailoring_unknown_technologies",
        "The title or summary names technologies the profile does not have: write it with facts from the profile only.",
        ErrorType.Validation,
        new Dictionary<string, object?> { ["sentences"] = warnings.Select(w => new { w.Field, w.Text, w.Technologies }).ToList() });

    private static Error OfferNotFound(Guid offerId) => Error.NotFound("offer_not_found", $"The offer {offerId} was not found.");
}
