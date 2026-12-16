using System.ComponentModel;
using Jmac.Desktop.Core.Cvs;
using Jmac.Desktop.Core.Users;
using ModelContextProtocol;
using ModelContextProtocol.Server;

namespace Jmac.Mcp.Tools;

[Description("A group of skills in the CV.")]
public sealed record DraftSkillGroup(
    [property: Description("The group's name in the CV language, e.g. Backend.")] string Category,
    [property: Description("Ids of skills from get_profile (skills[].skillId), most relevant first.")] IReadOnlyList<Guid> SkillIds);

[Description("A position of the profile in the CV.")]
public sealed record DraftPosition(
    [property: Description("The position's id from get_profile (experiences[].id).")] Guid ExperienceId,
    [property: Description("Ids of this position's bullets (experiences[].bullets[].id), in the order to show.")] IReadOnlyList<Guid> BulletIds);

[Description("A project of the profile in the CV.")]
public sealed record DraftProject(
    [property: Description("The project's id from get_profile (projects[].id).")] Guid ProjectId,
    [property: Description("Ids of this project's elements (projects[].elements[].id), in the order to show.")] IReadOnlyList<Guid> ElementIds);

[Description("The CV saved for the offer.")]
public sealed record OfferCvResult(
    [property: Description("The CV's id, for get_cv.")] Guid CvId,
    Guid OfferId,
    string Name,
    [property: Description("pl or en.")] string Language,
    DateTimeOffset CreatedAt,
    [property: Description("Whether the offer goes with this CV now; false when the user had chosen another one, which stays.")] bool ChosenForOffer,
    [property: Description("How well the profile covers the offer's skills (0–100), when the offer was read with the AI before; null otherwise.")] int? MatchScore,
    [property: Description("The offer's skills the profile does not have, when known.")] IReadOnlyList<string> MissingSkills,
    [property: Description("Where the user finds it.")] string Where);

[Description("The new CV.")]
public sealed record CreatedCvResult(
    [property: Description("The CV's id, for get_cv.")] Guid CvId,
    string Name,
    [property: Description("pl or en.")] string Language,
    DateTimeOffset CreatedAt,
    [property: Description("Where the user finds it.")] string Where);

/// <summary>
/// Claude prepares a CV the way the app's own tailoring does: it chooses facts of the profile library by ID, their order, the
/// title and the summary; the server checks them (only the user's facts, no technology outside the profile, one page) and
/// saves a new CV among the generated ones, for an offer or for none. An offer without a chosen CV gets the new one. A write:
/// it needs the user's permission in the desktop app and counts against the session's limits. Nothing is overwritten.
/// </summary>
[McpServerToolType]
public sealed class CvDraftTools(LocalData data, WriteGuard guard)
{
    private const int MaxNameLength = 200;

    [McpServerTool(Name = "tailor_cv_for_offer", Title = "Save a new CV for an offer", ReadOnly = false, Destructive = false, Idempotent = false, OpenWorld = false, UseStructuredContent = true)]
    [Description(
        "Saves a new CV for a saved offer, made of chosen facts of the profile. It is a complete CV at once, listed in the offer and " +
        "among the generated CVs of the CV creator. It is always a new CV: it never replaces one. When the offer has no chosen CV, it " +
        "becomes the offer's CV; a CV the user chose before stays chosen. First read " +
        "the offer (get_offer) and the profile (get_profile); choose only ids from the profile: positions with their bullets, " +
        "projects with their elements, skills in groups and certificates, most relevant to the offer first, at least one position, " +
        "project or group of skills. Keep it to one page: " +
        "at most 2 projects, 2 to 3 bullets per position and 2 to 3 elements per project are usual (the server refuses more than " +
        "12 positions, 6 bullets or elements of one, 4 projects, 8 skill groups, 40 skills or 10 certificates). Write the title " +
        "and a summary of 3 to 5 sentences in the CV language with facts from the profile only: a technology the profile does not " +
        "have is refused, also when the offer asks for it; tell the user about it instead. When refused, the answer says why and " +
        "nothing is saved: fix the choice and call again. When the answer is lost, look in list_cvs before calling again. Needs the " +
        "user's permission in the desktop app and the user signed in there.")]
    public async Task<OfferCvResult> TailorCvForOfferAsync(
        [Description("The offer's id (from search_offers).")] Guid offerId,
        [Description("The summary: 3 to 5 sentences in the CV language, only facts from the profile (at most 1500 characters).")] string summary,
        [Description("The positions to show, with their bullets.")] DraftPosition[] experiences,
        [Description("The skills to show, in groups.")] DraftSkillGroup[] skillGroups,
        [Description("The headline position, e.g. .NET Developer (at most 120 characters).")] string? title = null,
        [Description("The projects to show, with their elements.")] DraftProject[]? projects = null,
        [Description("Ids of certificates from get_profile (certifications[].id).")] Guid[]? certificationIds = null,
        [Description("pl or en: the profile's texts in this language (default: the offer's CV language, then the base CV's).")] string? language = null,
        [Description("The CV to take personal data, template, education and languages from (from list_cvs); default: the main CV in the language.")] Guid? baseCvId = null,
        [Description("The CV's name in the app, at most 200 characters (default: the headline and today's date).")] string? name = null,
        CancellationToken cancellationToken = default)
    {
        var cvName = Name(name);
        var proposal = Proposal(title, summary, skillGroups, experiences, projects, certificationIds, baseCvId, language);

        return await guard.OneAtATimeAsync(
            async () =>
            {
                if (await data.Offers.GetOfferAsync(offerId, cancellationToken) is null)
                {
                    throw new McpException("No offer has this id: use search_offers. Nothing was saved.");
                }

                await guard.EnsureAllowedAsync(cancellationToken);
                var created = await SaveAsync(() => data.GeneratedCvs.GenerateAsync(offerId, proposal, cvName, cancellationToken), cancellationToken);
                var chosen = created.ChosenForOffer == true;
                return new OfferCvResult(
                    created.Id,
                    offerId,
                    created.Name,
                    created.Language,
                    created.CreatedAt,
                    chosen,
                    created.Match?.Score,
                    created.Match?.Missing ?? [],
                    chosen
                        ? "In the web app: the offer's page, CV for this offer. The offer had no CV, so it goes with this one now; the user can open it, change it or choose another."
                        : "In the web app: the offer's page, CV for this offer, next to the CV the user chose before, which stays chosen. The user can choose this one there.");
            },
            cancellationToken);
    }

    [McpServerTool(Name = "create_cv", Title = "Save a new CV from the profile", ReadOnly = false, Destructive = false, Idempotent = false, OpenWorld = false, UseStructuredContent = true)]
    [Description(
        "Saves a new CV that is not for one offer, made of chosen facts of the profile; the user finds it among the generated CVs " +
        "of the CV creator. It is always a new CV: it never replaces one and never becomes the main CV. For a CV for a saved offer " +
        "use tailor_cv_for_offer. First read the profile (get_profile) and choose only its ids: positions with their bullets, " +
        "projects with their elements, skills in groups and certificates, at least one position, project or group of skills. Keep it " +
        "to one page: at most 2 projects, 2 to 3 bullets per position and 2 to 3 elements per project are usual (the server refuses " +
        "more than 12 positions, 6 bullets or elements of one, 4 projects, 8 skill groups, 40 skills or 10 certificates). Write the " +
        "title and a summary of 3 to 5 sentences in the CV language with facts from the profile only: a technology the profile does " +
        "not have is refused. Personal data, template, education and languages come from the base CV. When refused, the answer says " +
        "why and nothing is saved: fix the choice and call again. When the answer is lost, look in list_cvs before calling again. " +
        "Needs the user's permission in the desktop app and the user signed in there.")]
    public async Task<CreatedCvResult> CreateCvAsync(
        [Description("The summary: 3 to 5 sentences in the CV language, only facts from the profile (at most 1500 characters).")] string summary,
        [Description("The positions to show, with their bullets.")] DraftPosition[] experiences,
        [Description("The skills to show, in groups.")] DraftSkillGroup[] skillGroups,
        [Description("The headline position, e.g. .NET Developer (at most 120 characters).")] string? title = null,
        [Description("The projects to show, with their elements.")] DraftProject[]? projects = null,
        [Description("Ids of certificates from get_profile (certifications[].id).")] Guid[]? certificationIds = null,
        [Description("pl or en: the profile's texts in this language (default: the base CV's, else the language that has a main CV, Polish first).")] string? language = null,
        [Description("The CV to take personal data, template, education and languages from (from list_cvs); default: the main CV in the language.")] Guid? baseCvId = null,
        [Description("The CV's name in the app, at most 200 characters (default: the headline and today's date).")] string? name = null,
        CancellationToken cancellationToken = default)
    {
        var cvName = Name(name);
        var proposal = Proposal(title, summary, skillGroups, experiences, projects, certificationIds, baseCvId, language);
        return await guard.OneAtATimeAsync(
            async () =>
            {
                await guard.EnsureAllowedAsync(cancellationToken);
                var created = await SaveAsync(() => data.GeneratedCvs.GenerateAsync(offerId: null, proposal, cvName, cancellationToken), cancellationToken);
                return new CreatedCvResult(
                    created.Id,
                    created.Name,
                    created.Language,
                    created.CreatedAt,
                    "In the web app: CV creator, Saved CVs, the tab Generated by AI. The user can open it there, change it and assign it to an offer.");
            },
            cancellationToken);
    }

    private static string? Name(string? name)
    {
        var cvName = string.IsNullOrWhiteSpace(name) ? null : name.Trim();
        return cvName?.Length > MaxNameLength ? throw new McpException($"name: at most {MaxNameLength} characters.") : cvName;
    }

    private static CvDraftProposal Proposal(
        string? title,
        string summary,
        DraftSkillGroup[]? skillGroups,
        DraftPosition[]? experiences,
        DraftProject[]? projects,
        Guid[]? certificationIds,
        Guid? baseCvId,
        string? language)
    {
        var cvLanguage = language?.Trim().ToLowerInvariant();
        if (cvLanguage is not (null or "pl" or "en"))
        {
            throw new McpException("language must be pl or en.");
        }

        return new CvDraftProposal(
            title,
            summary,
            [.. (skillGroups ?? []).Select(g => new CvDraftSkillGroup(g.Category, g.SkillIds ?? []))],
            [.. (experiences ?? []).Select(e => new CvDraftPosition(e.ExperienceId, e.BulletIds ?? []))],
            [.. (projects ?? []).Select(p => new CvDraftProject(p.ProjectId, p.ElementIds ?? []))],
            certificationIds ?? [],
            Notes: [],
            BaseCvId: baseCvId,
            Language: cvLanguage);
    }

    private async Task<T> SaveAsync<T>(Func<Task<T>> save, CancellationToken cancellationToken)
    {
        try
        {
            return await AccountTools.FromAccountAsync(data, save, cancellationToken);
        }
        catch (CvDraftRefusedException refused)
        {
            var reasons = refused.Reasons.Count > 0 ? " " + string.Join(" ", refused.Reasons) : string.Empty;
            throw new McpException($"The server refused the CV ({refused.Code}).{reasons} Fix the proposal and call again; nothing was saved.");
        }
    }
}
