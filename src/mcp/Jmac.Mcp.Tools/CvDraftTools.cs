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

[Description("The CV draft saved for the user's review.")]
public sealed record CvDraftResult(
    Guid DraftId,
    Guid OfferId,
    [property: Description("pl or en.")] string Language,
    [property: Description("How well the profile covers the offer's skills (0–100), when the offer was read with the AI before; null otherwise.")] int? MatchScore,
    [property: Description("The offer's skills the profile does not have, when known.")] IReadOnlyList<string> MissingSkills,
    [property: Description("What the CV holds: positions, bullets, projects, skills, certificates.")] string Size,
    string Note);

[Description("The new CV.")]
public sealed record CreatedCvResult(
    [property: Description("The CV's id, for get_cv.")] Guid CvId,
    string Name,
    [property: Description("pl or en.")] string Language,
    DateTimeOffset CreatedAt,
    [property: Description("Where the user finds it.")] string Where);

/// <summary>
/// Claude prepares a CV for an offer the way the app's own tailoring does: it chooses facts of the profile library by ID,
/// their order, the title and the summary; the server checks them (only the user's facts, no technology outside the
/// profile, one page) and keeps the CV as a draft the user reviews and approves in the app. A write: it needs the user's
/// permission in the desktop app and counts against the session's limits. Nothing is overwritten. A CV that is for no offer
/// is made of the same choice, with the same checks, and saved at once as a new CV among the generated ones.
/// </summary>
[McpServerToolType]
public sealed class CvDraftTools(LocalData data, WriteGuard guard)
{
    private const int MaxNameLength = 200;

    [McpServerTool(Name = "tailor_cv_for_offer", Title = "Prepare a CV for an offer (a draft to approve)", ReadOnly = false, Destructive = false, Idempotent = false, OpenWorld = false, UseStructuredContent = true)]
    [Description(
        "Saves a CV tailored to an offer as a draft the user reviews and approves in the app (it never replaces a CV). First read " +
        "the offer (get_offer) and the profile (get_profile); choose only ids from the profile: positions with their bullets, " +
        "projects with their elements, skills in groups and certificates, most relevant to the offer first. Keep it to one page: " +
        "at most 2 projects, 2 to 3 bullets per position and 2 to 3 elements per project are usual (the server refuses more than " +
        "12 positions, 6 bullets or elements of one, 4 projects, 8 skill groups, 40 skills or 10 certificates). Write the title " +
        "and a summary of 3 to 5 sentences in the CV language with facts from the profile only: a summary naming a technology the " +
        "profile does not have is refused. When refused, the answer says why: fix the proposal and call again. Needs the user's " +
        "permission in the desktop app and the user signed in there.")]
    public async Task<CvDraftResult> TailorCvForOfferAsync(
        [Description("The offer's id (from search_offers).")] Guid offerId,
        [Description("The summary: 3 to 5 sentences in the CV language, only facts from the profile (at most 1500 characters).")] string summary,
        [Description("The positions to show, with their bullets.")] DraftPosition[] experiences,
        [Description("The skills to show, in groups.")] DraftSkillGroup[] skillGroups,
        [Description("The headline position, e.g. .NET Developer (at most 120 characters).")] string? title = null,
        [Description("The projects to show, with their elements.")] DraftProject[]? projects = null,
        [Description("Ids of certificates from get_profile (certifications[].id).")] Guid[]? certificationIds = null,
        [Description("pl or en: the profile's texts in this language (default: the offer's CV language, then the base CV's).")] string? language = null,
        [Description("The CV to take personal data, template, education and languages from (from list_cvs); default: the main CV in the language.")] Guid? baseCvId = null,
        [Description("Short remarks for the user (e.g. a required skill the profile lacks), at most 10.")] string[]? notes = null,
        CancellationToken cancellationToken = default)
    {
        if ((notes?.Length ?? 0) > 10)
        {
            throw new McpException("notes: at most 10.");
        }

        var proposal = Proposal(title, summary, skillGroups, experiences, projects, certificationIds, notes, baseCvId, language);

        return await guard.OneAtATimeAsync(
            async () =>
            {
                if (await data.Offers.GetOfferAsync(offerId, cancellationToken) is null)
                {
                    throw new McpException("No offer has this id: use search_offers. Nothing was saved.");
                }

                await guard.EnsureAllowedAsync(cancellationToken);
                var created = await SaveAsync(() => data.CvDrafts.CreateAsync(offerId, proposal, cancellationToken), cancellationToken);
                return new CvDraftResult(
                    created.Draft.Id,
                    offerId,
                    created.Draft.Language,
                    created.Match?.Score,
                    created.Match?.Missing ?? [],
                    $"{created.Positions} positions, {created.Bullets} bullets, {created.Projects} projects, {created.Skills} skills, {created.Certificates} certificates",
                    "Saved as a draft. The user reviews it in the app (the offer's Tailor CV page, which shows what changes against the base " +
                    "CV) and approves it there as a new CV of the offer; nothing else was changed.");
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
        var cvName = string.IsNullOrWhiteSpace(name) ? null : name.Trim();
        if (cvName?.Length > MaxNameLength)
        {
            throw new McpException($"name: at most {MaxNameLength} characters.");
        }

        var proposal = Proposal(title, summary, skillGroups, experiences, projects, certificationIds, notes: null, baseCvId, language);
        return await guard.OneAtATimeAsync(
            async () =>
            {
                await guard.EnsureAllowedAsync(cancellationToken);
                var created = await SaveAsync(() => data.GeneratedCvs.GenerateAsync(proposal, cvName, cancellationToken), cancellationToken);
                return new CreatedCvResult(
                    created.Id,
                    created.Name,
                    created.Language,
                    created.CreatedAt,
                    "In the web app: CV creator, Saved CVs, the tab Generated by AI. The user can open it there, change it and assign it to an offer.");
            },
            cancellationToken);
    }

    private static CvDraftProposal Proposal(
        string? title,
        string summary,
        DraftSkillGroup[]? skillGroups,
        DraftPosition[]? experiences,
        DraftProject[]? projects,
        Guid[]? certificationIds,
        string[]? notes,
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
            notes ?? [],
            baseCvId,
            cvLanguage);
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
