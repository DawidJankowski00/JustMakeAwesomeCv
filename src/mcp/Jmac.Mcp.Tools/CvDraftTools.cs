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

/// <summary>
/// Claude prepares a CV for an offer the way the app's own tailoring does: it chooses facts of the profile library by ID,
/// their order, the title and the summary; the server checks them (only the user's facts, no technology outside the
/// profile, one page) and keeps the CV as a draft the user reviews and approves in the app. A write: it needs the user's
/// permission in the desktop app and counts against the session's limits. Nothing is overwritten.
/// </summary>
[McpServerToolType]
public sealed class CvDraftTools(LocalData data, WriteGuard guard)
{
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
        if (language is not null && language.Trim().ToLowerInvariant() is not ("pl" or "en"))
        {
            throw new McpException("language must be pl or en.");
        }

        if ((notes?.Length ?? 0) > 10)
        {
            throw new McpException("notes: at most 10.");
        }

        var proposal = new CvDraftProposal(
            title,
            summary,
            [.. (skillGroups ?? []).Select(g => new CvDraftSkillGroup(g.Category, g.SkillIds ?? []))],
            [.. (experiences ?? []).Select(e => new CvDraftPosition(e.ExperienceId, e.BulletIds ?? []))],
            [.. (projects ?? []).Select(p => new CvDraftProject(p.ProjectId, p.ElementIds ?? []))],
            certificationIds ?? [],
            notes ?? [],
            baseCvId,
            language?.Trim().ToLowerInvariant());

        return await guard.OneAtATimeAsync(
            async () =>
            {
                if (await data.Offers.GetOfferAsync(offerId, cancellationToken) is null)
                {
                    throw new McpException("No offer has this id: use search_offers. Nothing was saved.");
                }

                await guard.EnsureAllowedAsync(cancellationToken);
                var created = await SaveAsync(offerId, proposal, cancellationToken);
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

    private async Task<CvDraftCreated> SaveAsync(Guid offerId, CvDraftProposal proposal, CancellationToken cancellationToken)
    {
        try
        {
            return await AccountTools.FromAccountAsync(data, () => data.CvDrafts.CreateAsync(offerId, proposal, cancellationToken), cancellationToken);
        }
        catch (CvDraftRefusedException refused)
        {
            var reasons = refused.Reasons.Count > 0 ? " " + string.Join(" ", refused.Reasons) : string.Empty;
            throw new McpException($"The server refused the CV ({refused.Code}).{reasons} Fix the proposal and call again; nothing was saved.");
        }
    }
}
