using System.Text.Json;
using Jmac.Modules.Profile.Domain;
using Jmac.Modules.Profile.Persistence;
using Jmac.SharedKernel;
using Jmac.SharedKernel.Contracts;
using Jmac.SharedKernel.Results;
using Jmac.SharedKernel.Users;
using Microsoft.EntityFrameworkCore;

namespace Jmac.Modules.Profile.Features;

/// <summary>
/// Manages the profile proposals inbox: scans public GitHub repositories through <see cref="IGitHubProfileSource"/>,
/// detects duplicates and similar items against the user's profile library, optionally auto-saves <see cref="ProposalMatch.New"/>
/// proposals when the user enabled it, and handles approve / edit / merge / drop actions.
/// </summary>
internal sealed partial class ProposalService(
    ProfileDbContext db,
    ProfileLibrary library,
    IGitHubProfileSource githubSource,
    IProfileDocumentReader documentReader,
    ISkillCatalog catalog,
    ICurrentUser currentUser,
    IIdGenerator ids,
    TimeProvider time)
{
    public const string SourceGitHub = "github";

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public async Task<ProposalsInboxResponse> GetInboxAsync(CancellationToken cancellationToken)
    {
        var pending = await db.Proposals.AsNoTracking()
            .Where(p => p.Status == ProposalStatus.Pending)
            .OrderByDescending(p => p.CreatedAt)
            .Take(200)
            .ToListAsync(cancellationToken);

        var autoSaved = await db.Proposals.AsNoTracking()
            .Where(p => p.Status == ProposalStatus.AutoSaved)
            .OrderByDescending(p => p.ResolvedAt ?? p.CreatedAt)
            .Take(30)
            .ToListAsync(cancellationToken);

        var recentResolved = await db.Proposals.AsNoTracking()
            .Where(p => p.Status == ProposalStatus.Approved || p.Status == ProposalStatus.Merged || p.Status == ProposalStatus.Dropped)
            .OrderByDescending(p => p.ResolvedAt ?? p.CreatedAt)
            .Take(20)
            .ToListAsync(cancellationToken);

        var settings = await GetSettingsAsync(cancellationToken);
        return new ProposalsInboxResponse(
            [.. pending.Select(ToResponse)],
            [.. autoSaved.Select(ToResponse)],
            [.. recentResolved.Select(ToResponse)],
            settings);
    }

    public async Task<ProposalSettingsResponse> GetSettingsAsync(CancellationToken cancellationToken)
    {
        var settings = await db.ProposalSettings.AsNoTracking().FirstOrDefaultAsync(cancellationToken);
        return new ProposalSettingsResponse(settings?.AutoSaveNew ?? false, settings?.GitHubAccount);
    }

    public async Task<ProposalSettingsResponse> UpdateSettingsAsync(
        UpdateProposalSettingsRequest request, CancellationToken cancellationToken)
    {
        var settings = await db.ProposalSettings.FirstOrDefaultAsync(cancellationToken);
        if (settings is null)
        {
            settings = new ProposalSettings(ids.NewId(), currentUser.RequiredUserId, request.AutoSaveNew, request.GitHubAccount);
            db.ProposalSettings.Add(settings);
        }
        else
        {
            settings.Update(request.AutoSaveNew, request.GitHubAccount);
        }

        await db.SaveChangesAsync(cancellationToken);
        return new ProposalSettingsResponse(settings.AutoSaveNew, settings.GitHubAccount);
    }

    public async Task<Result<ProposeFromGitHubResponse>> ProposeFromGitHubAsync(
        ProposeFromGitHubRequest request, CancellationToken cancellationToken)
    {
        var scan = await githubSource.ScanAsync(request.Account, request.Repositories, request.UseAi, cancellationToken);
        if (!scan.IsSuccess)
        {
            return scan.Error;
        }

        var userId = currentUser.RequiredUserId;
        var now = time.GetUtcNow();
        var storedSettings = await db.ProposalSettings.AsNoTracking().FirstOrDefaultAsync(cancellationToken);
        var autoSaveRequested = storedSettings?.AutoSaveNew ?? false;
        var configuredAccount = storedSettings?.GitHubAccount;
        var autoSaveNew = autoSaveRequested
            && !string.IsNullOrWhiteSpace(configuredAccount)
            && string.Equals(configuredAccount.Trim(), scan.Value.Account, StringComparison.OrdinalIgnoreCase);

        var notices = new List<string>(scan.Value.Notices);
        if (autoSaveRequested && !autoSaveNew)
        {
            notices.Add("auto_save_skipped_other_account");
        }

        var existingSkills = await LoadExistingSkillsAsync(cancellationToken);
        var existingProjects = await LoadExistingProjectsAsync(cancellationToken);
        var nextProjectSort = existingProjects.Count == 0
            ? 0
            : await db.Projects.AsNoTracking().MaxAsync(p => (int?)p.SortOrder, cancellationToken) + 1 ?? 0;

        var pendingKeys = new HashSet<string>(
            await db.Proposals.AsNoTracking()
                .Where(p => p.Status == ProposalStatus.Pending)
                .Select(p => p.DedupKey)
                .ToListAsync(cancellationToken),
            StringComparer.OrdinalIgnoreCase);

        var created = new List<ProfileProposal>();
        var autoSaved = new List<ProfileProposal>();
        var skippedIdentical = 0;
        var skippedPending = 0;

        // Aggregate verified catalogue skills across all scanned repositories in this call.
        var skillCandidates = new Dictionary<Guid, SkillCandidateBuilder>();

        foreach (var repo in scan.Value.Projects)
        {
            var techLine = repo.Technologies.Count > 0
                ? string.Join(", ", repo.Technologies.Select(t => t.Name).Distinct(StringComparer.OrdinalIgnoreCase))
                : null;
            if (techLine is { Length: > 1000 })
            {
                techLine = techLine[..1000].TrimEnd(',', ' ');
            }

            var elements = repo.Elements
                .Where(e => !string.IsNullOrWhiteSpace(e.TextPl) || !string.IsNullOrWhiteSpace(e.TextEn))
                .Take(40)
                .Select(e => new ProjectProposalElementPayload(
                    Truncate(e.TextPl, 1000),
                    Truncate(e.TextEn, 1000),
                    Enum.IsDefined((ProjectElementKind)e.Kind) ? (ProjectElementKind)e.Kind : ProjectElementKind.Feature,
                    e.Source,
                    Truncate(e.Evidence, 300)))
                .ToList();

            var payload = new ProjectProposalPayload(
                Truncate(repo.Name, 200) ?? repo.Name,
                Truncate(repo.Url, 500),
                Truncate(repo.DescriptionPl, 2000),
                Truncate(repo.DescriptionEn, 2000),
                techLine,
                IsPublic: true,
                elements);

            var outcome = ProposalMatcher.MatchProject(payload, existingProjects);
            if (outcome.IsIdentical)
            {
                skippedIdentical++;
            }
            else
            {
                var dedupKey = ProjectDedupKey(repo.Account, repo.Name);
                if (!pendingKeys.Add(dedupKey))
                {
                    skippedPending++;
                }
                else
                {
                    var warnings = BuildWarnings(repo);
                    var evidence = BuildProjectEvidence(repo);
                    var proposal = new ProfileProposal(
                        ids.NewId(),
                        userId,
                        ProposalKind.Project,
                        outcome.Match,
                        outcome.MatchedEntryId,
                        outcome.MatchedEntryName,
                        SourceGitHub,
                        $"{repo.Account}/{repo.Name}",
                        repo.Url,
                        payload.Name,
                        evidence,
                        JsonSerializer.Serialize(payload, Json),
                        warnings.Count > 0 ? JsonSerializer.Serialize(warnings, Json) : null,
                        dedupKey);

                    db.Proposals.Add(proposal);

                    if (autoSaveNew && outcome.Match == ProposalMatch.New)
                    {
                        var savedProject = AddProjectToLibrary(userId, payload, nextProjectSort++);
                        proposal.MarkAutoSaved(savedProject.Id, now);
                        existingProjects.Add(new ProposalMatcher.ExistingProject(
                            savedProject.Id,
                            savedProject.Name,
                            savedProject.Link,
                            GitHubLink.Normalize(savedProject.Link),
                            savedProject.DescriptionPl,
                            savedProject.DescriptionEn,
                            savedProject.Tech,
                            [.. payload.Elements.Select(e => ProposalMatcher.NormalizeElement(e.TextEn, e.TextPl))]));
                        autoSaved.Add(proposal);
                    }
                    else
                    {
                        created.Add(proposal);
                    }
                }
            }

            foreach (var tech in repo.Technologies)
            {
                // Only propose standalone skills from structured repository metadata (languages, topics, description),
                // never from README prose where other tools may be mentioned in comparisons or prompt injections.
                if (string.Equals(tech.Source, "Readme", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                if (!skillCandidates.TryGetValue(tech.SkillId, out var builder))
                {
                    builder = new SkillCandidateBuilder(tech.SkillId, tech.Name);
                    skillCandidates[tech.SkillId] = builder;
                }

                builder.AddSource($"{repo.Account}/{repo.Name}", repo.Url, tech.Source);
            }
        }

        foreach (var candidate in skillCandidates.Values)
        {
            var outcome = ProposalMatcher.MatchSkill(candidate.SkillId, candidate.Name, existingSkills);
            if (outcome.IsIdentical)
            {
                skippedIdentical++;
                continue;
            }

            var dedupKey = SkillDedupKey(candidate.SkillId);
            if (!pendingKeys.Add(dedupKey))
            {
                skippedPending++;
                continue;
            }

            var payload = new SkillProposalPayload(candidate.SkillId, candidate.Name, Category: null, Note: null);
            var proposal = new ProfileProposal(
                ids.NewId(),
                userId,
                ProposalKind.Skill,
                outcome.Match,
                outcome.MatchedEntryId,
                outcome.MatchedEntryName,
                SourceGitHub,
                candidate.PrimarySourceLabel,
                candidate.PrimarySourceUrl,
                candidate.Name,
                candidate.BuildEvidence(),
                JsonSerializer.Serialize(payload, Json),
                warningsJson: null,
                dedupKey);

            db.Proposals.Add(proposal);

            if (autoSaveNew && outcome.Match == ProposalMatch.New && candidate.HasStructuredSource)
            {
                var userSkill = new UserSkill(ids.NewId(), userId, candidate.SkillId);
                db.UserSkills.Add(userSkill);
                proposal.MarkAutoSaved(userSkill.Id, now);
                existingSkills.Add(new ProposalMatcher.ExistingSkill(
                    userSkill.Id, candidate.SkillId, Skill.ToSlug(candidate.Name), candidate.Name, Skill.ToAliasKey(candidate.Name)));
                autoSaved.Add(proposal);
            }
            else
            {
                created.Add(proposal);
            }
        }

        await db.SaveChangesAsync(cancellationToken);

        return new ProposeFromGitHubResponse(
            scan.Value.Account,
            [.. created.Select(ToResponse)],
            [.. autoSaved.Select(ToResponse)],
            skippedIdentical,
            skippedPending,
            scan.Value.Truncated,
            notices,
            scan.Value.RemainingRepositories);
    }

    public async Task<Result<ProfileProposalResponse>> ApproveAsync(
        Guid id, ApproveProposalRequest? request, CancellationToken cancellationToken)
    {
        var proposal = await db.Proposals.FirstOrDefaultAsync(p => p.Id == id, cancellationToken);
        if (proposal is null)
        {
            return Error.NotFound("proposal_not_found", "Proposal was not found.");
        }

        if (proposal.Status != ProposalStatus.Pending)
        {
            return Error.Conflict("proposal_already_resolved", "This proposal has already been resolved.");
        }

        var userId = currentUser.RequiredUserId;
        var now = time.GetUtcNow();

        switch (proposal.Kind)
        {
            case ProposalKind.Skill:
                {
                    var payload = request?.Skill ?? Deserialize<SkillProposalPayload>(proposal.PayloadJson);
                    if (payload is null || string.IsNullOrWhiteSpace(payload.Name))
                    {
                        return Error.Validation("proposal_payload_invalid", "Skill proposal payload is missing a name.");
                    }

                    Guid skillId;
                    if (payload.SkillId is { } requestedSkillId
                        && await db.Skills.AnyAsync(s => s.Id == requestedSkillId && (s.IsApproved || s.CreatedByUserId == userId), cancellationToken))
                    {
                        skillId = requestedSkillId;
                    }
                    else
                    {
                        skillId = (await library.ResolveAsync(payload.Name, payload.Category, cancellationToken)).Skill.Id;
                    }

                    var userSkill = await db.UserSkills.FirstOrDefaultAsync(s => s.SkillId == skillId, cancellationToken);
                    if (userSkill is null)
                    {
                        userSkill = new UserSkill(ids.NewId(), userId, skillId);
                        userSkill.Update(level: null, years: null, lastUsedYear: null, isHighlighted: false, note: payload.Note);
                        db.UserSkills.Add(userSkill);
                    }
                    else if (string.IsNullOrWhiteSpace(userSkill.Note) && !string.IsNullOrWhiteSpace(payload.Note))
                    {
                        userSkill.Update(userSkill.Level, userSkill.YearsOfExperience, userSkill.LastUsedYear, userSkill.IsHighlighted, payload.Note);
                    }

                    proposal.UpdatePayload(payload.Name, JsonSerializer.Serialize(payload with { SkillId = skillId }, Json));
                    proposal.MarkApproved(userSkill.Id, now);
                    break;
                }

            case ProposalKind.Project:
                {
                    var payload = request?.Project ?? Deserialize<ProjectProposalPayload>(proposal.PayloadJson);
                    if (payload is null || string.IsNullOrWhiteSpace(payload.Name))
                    {
                        return Error.Validation("proposal_payload_invalid", "Project proposal payload is missing a name.");
                    }

                    var nextSort = (await db.Projects.AsNoTracking().MaxAsync(p => (int?)p.SortOrder, cancellationToken) ?? -1) + 1;
                    var project = AddProjectToLibrary(userId, payload, nextSort);
                    proposal.UpdatePayload(payload.Name, JsonSerializer.Serialize(payload, Json));
                    proposal.MarkApproved(project.Id, now);
                    break;
                }

            default:
                {
                    var saved = await SaveDocumentEntryAsync(proposal, userId, cancellationToken);
                    if (saved is null)
                    {
                        return Error.Validation("proposal_payload_invalid", "The proposal payload is invalid.");
                    }

                    proposal.MarkApproved(saved.Value, now);
                    break;
                }
        }

        await db.SaveChangesAsync(cancellationToken);
        return ToResponse(proposal);
    }

    public async Task<Result<ProfileProposalResponse>> MergeAsync(Guid id, CancellationToken cancellationToken)
    {
        var proposal = await db.Proposals.FirstOrDefaultAsync(p => p.Id == id, cancellationToken);
        if (proposal is null)
        {
            return Error.NotFound("proposal_not_found", "Proposal was not found.");
        }

        if (proposal.Status != ProposalStatus.Pending)
        {
            return Error.Conflict("proposal_already_resolved", "This proposal has already been resolved.");
        }

        if (proposal.MatchedEntryId is not { } targetId)
        {
            return Error.Validation("proposal_no_match", "This proposal has no matching library entry to merge with.");
        }

        var userId = currentUser.RequiredUserId;
        var now = time.GetUtcNow();

        switch (proposal.Kind)
        {
            case ProposalKind.Project:
                {
                    var existing = await db.Projects.FirstOrDefaultAsync(p => p.Id == targetId, cancellationToken);
                    if (existing is null)
                    {
                        return Error.NotFound("project_not_found", "The matched project no longer exists.");
                    }

                    var payload = Deserialize<ProjectProposalPayload>(proposal.PayloadJson);
                    if (payload is null)
                    {
                        return Error.Validation("proposal_payload_invalid", "Project proposal payload is invalid.");
                    }

                    var existingElements = await db.ProjectElements
                        .Where(e => e.ProjectId == existing.Id)
                        .OrderBy(e => e.SortOrder)
                        .ToListAsync(cancellationToken);

                    // Preserve user-written fields; only fill missing link/descriptions and append missing tech & elements.
                    existing.Update(
                        existing.Name,
                        string.IsNullOrWhiteSpace(existing.Link) ? payload.Link : existing.Link,
                        string.IsNullOrWhiteSpace(existing.DescriptionPl) ? payload.DescriptionPl : existing.DescriptionPl,
                        string.IsNullOrWhiteSpace(existing.DescriptionEn) ? payload.DescriptionEn : existing.DescriptionEn,
                        ProposalMatcher.MergeTech(existing.Tech, payload.Tech),
                        existing.IsPublic,
                        existing.SortOrder);

                    var existingKeys = new HashSet<string>(
                        existingElements.Select(e => ProposalMatcher.NormalizeElement(e.TextEn, e.TextPl)),
                        StringComparer.Ordinal);
                    var nextOrder = existingElements.Count == 0 ? 0 : existingElements.Max(e => e.SortOrder) + 1;

                    foreach (var incoming in payload.Elements)
                    {
                        if (existingElements.Count >= 40)
                        {
                            break;
                        }

                        var key = ProposalMatcher.NormalizeElement(incoming.TextEn, incoming.TextPl);
                        if (key.Length == 0 || !existingKeys.Add(key))
                        {
                            continue;
                        }

                        var element = new ProjectElement(ids.NewId(), userId, existing.Id);
                        element.Update(incoming.TextPl, incoming.TextEn, incoming.Kind, nextOrder++);
                        db.ProjectElements.Add(element);
                        existingElements.Add(element);
                    }

                    proposal.MarkMerged(existing.Id, now);
                    break;
                }

            case ProposalKind.Skill:
                {
                    var existing = await db.UserSkills.FirstOrDefaultAsync(s => s.Id == targetId, cancellationToken);
                    if (existing is null)
                    {
                        return Error.NotFound("skill_not_found", "The matched skill no longer exists.");
                    }

                    var payload = Deserialize<SkillProposalPayload>(proposal.PayloadJson);
                    if (payload is not null && string.IsNullOrWhiteSpace(existing.Note) && !string.IsNullOrWhiteSpace(payload.Note))
                    {
                        existing.Update(existing.Level, existing.YearsOfExperience, existing.LastUsedYear, existing.IsHighlighted, payload.Note);
                    }

                    proposal.MarkMerged(existing.Id, now);
                    break;
                }

            default:
                {
                    var merged = await MergeDocumentEntryAsync(proposal, targetId, userId, cancellationToken);
                    if (!merged.IsSuccess)
                    {
                        return merged.Error;
                    }

                    proposal.MarkMerged(targetId, now);
                    break;
                }
        }

        await db.SaveChangesAsync(cancellationToken);
        return ToResponse(proposal);
    }

    public async Task<Result<ProfileProposalResponse>> DropAsync(Guid id, CancellationToken cancellationToken)
    {
        var proposal = await db.Proposals.FirstOrDefaultAsync(p => p.Id == id, cancellationToken);
        if (proposal is null)
        {
            return Error.NotFound("proposal_not_found", "Proposal was not found.");
        }

        if (proposal.Status != ProposalStatus.Pending)
        {
            return Error.Conflict("proposal_already_resolved", "This proposal has already been resolved.");
        }

        proposal.MarkDropped(time.GetUtcNow());
        await db.SaveChangesAsync(cancellationToken);
        return ToResponse(proposal);
    }

    public async Task<ApproveAllNewResponse> ApproveAllNewAsync(CancellationToken cancellationToken)
    {
        var userId = currentUser.RequiredUserId;
        var now = time.GetUtcNow();
        var pendingNew = await db.Proposals
            .Where(p => p.Status == ProposalStatus.Pending && p.Match == ProposalMatch.New)
            .OrderBy(p => p.CreatedAt)
            .ToListAsync(cancellationToken);

        if (pendingNew.Count == 0)
        {
            return new ApproveAllNewResponse(0, 0);
        }

        var existingSkills = await LoadExistingSkillsAsync(cancellationToken);
        var existingProjects = await LoadExistingProjectsAsync(cancellationToken);
        var nextProjectSort = (await db.Projects.AsNoTracking().MaxAsync(p => (int?)p.SortOrder, cancellationToken) ?? -1) + 1;

        var approved = 0;
        var skipped = 0;

        foreach (var proposal in pendingNew)
        {
            if (proposal.Kind == ProposalKind.Skill)
            {
                var payload = Deserialize<SkillProposalPayload>(proposal.PayloadJson);
                if (payload is null || string.IsNullOrWhiteSpace(payload.Name))
                {
                    skipped++;
                    continue;
                }

                var recheck = ProposalMatcher.MatchSkill(payload.SkillId, payload.Name, existingSkills);
                if (recheck.IsIdentical)
                {
                    proposal.MarkDropped(now);
                    skipped++;
                    continue;
                }

                Guid skillId;
                if (payload.SkillId is { } requestedSkillId
                    && await db.Skills.AnyAsync(s => s.Id == requestedSkillId && (s.IsApproved || s.CreatedByUserId == userId), cancellationToken))
                {
                    skillId = requestedSkillId;
                }
                else
                {
                    skillId = (await library.ResolveAsync(payload.Name, payload.Category, cancellationToken)).Skill.Id;
                }

                var userSkill = new UserSkill(ids.NewId(), userId, skillId);
                userSkill.Update(level: null, years: null, lastUsedYear: null, isHighlighted: false, note: payload.Note);
                db.UserSkills.Add(userSkill);
                proposal.MarkApproved(userSkill.Id, now);
                existingSkills.Add(new ProposalMatcher.ExistingSkill(
                    userSkill.Id, skillId, Skill.ToSlug(payload.Name), payload.Name, Skill.ToAliasKey(payload.Name)));
                approved++;
            }
            else if (proposal.Kind == ProposalKind.Project)
            {
                var payload = Deserialize<ProjectProposalPayload>(proposal.PayloadJson);
                if (payload is null || string.IsNullOrWhiteSpace(payload.Name))
                {
                    skipped++;
                    continue;
                }

                var recheck = ProposalMatcher.MatchProject(payload, existingProjects);
                if (recheck.IsIdentical)
                {
                    proposal.MarkDropped(now);
                    skipped++;
                    continue;
                }

                var project = AddProjectToLibrary(userId, payload, nextProjectSort++);
                proposal.MarkApproved(project.Id, now);
                existingProjects.Add(new ProposalMatcher.ExistingProject(
                    project.Id,
                    project.Name,
                    project.Link,
                    GitHubLink.Normalize(project.Link),
                    project.DescriptionPl,
                    project.DescriptionEn,
                    project.Tech,
                    [.. payload.Elements.Select(e => ProposalMatcher.NormalizeElement(e.TextEn, e.TextPl))]));
                approved++;
            }
            else if (await SaveDocumentEntryAsync(proposal, userId, cancellationToken) is { } saved)
            {
                proposal.MarkApproved(saved, now);
                approved++;
            }
            else
            {
                skipped++;
            }
        }

        await db.SaveChangesAsync(cancellationToken);
        return new ApproveAllNewResponse(approved, skipped);
    }

    private Project AddProjectToLibrary(Guid userId, ProjectProposalPayload payload, int sortOrder)
    {
        var project = new Project(ids.NewId(), userId);
        project.Update(
            payload.Name,
            payload.Link,
            payload.DescriptionPl,
            payload.DescriptionEn,
            payload.Tech,
            payload.IsPublic,
            sortOrder);
        db.Projects.Add(project);

        var order = 0;
        foreach (var item in payload.Elements.Take(40))
        {
            if (string.IsNullOrWhiteSpace(item.TextPl) && string.IsNullOrWhiteSpace(item.TextEn))
            {
                continue;
            }

            var element = new ProjectElement(ids.NewId(), userId, project.Id);
            element.Update(item.TextPl, item.TextEn, item.Kind, order++);
            db.ProjectElements.Add(element);
        }

        return project;
    }

    private async Task<List<ProposalMatcher.ExistingSkill>> LoadExistingSkillsAsync(CancellationToken cancellationToken)
    {
        var rows = await (from userSkill in db.UserSkills.AsNoTracking()
                          join skill in db.Skills.AsNoTracking() on userSkill.SkillId equals skill.Id
                          select new { userSkill.Id, skill.Slug, skill.Name, SkillId = skill.Id })
            .ToListAsync(cancellationToken);

        return [.. rows.Select(r => new ProposalMatcher.ExistingSkill(r.Id, r.SkillId, r.Slug, r.Name, Skill.ToAliasKey(r.Name)))];
    }

    private async Task<List<ProposalMatcher.ExistingProject>> LoadExistingProjectsAsync(CancellationToken cancellationToken)
    {
        var projects = await db.Projects.AsNoTracking().ToListAsync(cancellationToken);
        var elements = (await db.ProjectElements.AsNoTracking().ToListAsync(cancellationToken)).ToLookup(e => e.ProjectId);

        return [.. projects.Select(p => new ProposalMatcher.ExistingProject(
            p.Id,
            p.Name,
            p.Link,
            GitHubLink.Normalize(p.Link),
            p.DescriptionPl,
            p.DescriptionEn,
            p.Tech,
            [.. elements[p.Id].Select(e => ProposalMatcher.NormalizeElement(e.TextEn, e.TextPl))]))];
    }

    private static string ProjectDedupKey(string account, string name) =>
        $"project:gh:{account}/{name}".ToLowerInvariant();

    private static string SkillDedupKey(Guid skillId) =>
        $"skill:{skillId:D}";

    private static List<ProposalWarningItem> BuildWarnings(GitHubProjectCandidate repo)
    {
        var list = new List<ProposalWarningItem>();
        foreach (var w in repo.Warnings)
        {
            list.Add(new ProposalWarningItem(w.Kind, w.Value));
        }

        return list;
    }

    private static string BuildProjectEvidence(GitHubProjectCandidate repo)
    {
        var parts = new List<string> { $"GitHub repository {repo.Account}/{repo.Name}" };
        if (repo.Technologies.Count > 0)
        {
            var sources = repo.Technologies.Select(t => t.Source).Distinct(StringComparer.OrdinalIgnoreCase);
            parts.Add($"technologies from {string.Join(", ", sources)}");
        }

        if (repo.Elements.Count > 0)
        {
            var firstEvidence = repo.Elements[0].Evidence;
            if (!string.IsNullOrWhiteSpace(firstEvidence))
            {
                parts.Add($"\"{Truncate(firstEvidence, 160)}\"");
            }
        }
        else if (!string.IsNullOrWhiteSpace(repo.RepositoryDescription))
        {
            parts.Add($"\"{Truncate(repo.RepositoryDescription, 160)}\"");
        }

        var combined = string.Join(" — ", parts);
        return Truncate(combined, 2000) ?? combined;
    }

    private static string? Truncate(string? value, int maxLength)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        var trimmed = value.Trim();
        return trimmed.Length <= maxLength ? trimmed : trimmed[..maxLength].TrimEnd();
    }

    private static T? Deserialize<T>(string json)
        where T : class
    {
        try
        {
            return JsonSerializer.Deserialize<T>(json, Json);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static ProfileProposalResponse ToResponse(ProfileProposal p)
    {
        SkillProposalPayload? skill = p.Kind == ProposalKind.Skill ? Deserialize<SkillProposalPayload>(p.PayloadJson) : null;
        ProjectProposalPayload? project = p.Kind == ProposalKind.Project ? Deserialize<ProjectProposalPayload>(p.PayloadJson) : null;
        var warnings = string.IsNullOrWhiteSpace(p.WarningsJson)
            ? []
            : Deserialize<List<ProposalWarningItem>>(p.WarningsJson) ?? [];

        return new ProfileProposalResponse(
            p.Id,
            p.Kind,
            p.Status,
            p.Match,
            p.MatchedEntryId,
            p.MatchedEntryName,
            p.SavedEntryId,
            p.SourceKind,
            p.SourceLabel,
            p.SourceUrl,
            p.Title,
            p.Evidence,
            skill,
            project,
            warnings,
            p.CreatedAt,
            p.ResolvedAt,
            p.Kind == ProposalKind.Experience ? Deserialize<ExperienceProposalPayload>(p.PayloadJson) : null,
            p.Kind == ProposalKind.Certification ? Deserialize<CertificationProposalPayload>(p.PayloadJson) : null,
            p.Kind == ProposalKind.Education ? Deserialize<EducationProposalPayload>(p.PayloadJson) : null,
            p.Kind == ProposalKind.Language ? Deserialize<LanguageProposalPayload>(p.PayloadJson) : null);
    }

    private sealed class SkillCandidateBuilder(Guid skillId, string name)
    {
        private readonly List<(string Repo, string Url, string Source)> _sources = [];

        public Guid SkillId { get; } = skillId;

        public string Name { get; } = name;

        public string PrimarySourceLabel => _sources[0].Repo;

        public string PrimarySourceUrl => _sources[0].Url;

        /// <summary>True when the skill came from GitHub Languages or Topics (not only free-text Description prose).</summary>
        public bool HasStructuredSource => _sources.Exists(s =>
            string.Equals(s.Source, "Languages", StringComparison.OrdinalIgnoreCase)
            || string.Equals(s.Source, "Topics", StringComparison.OrdinalIgnoreCase));

        public void AddSource(string repo, string url, string source)
        {
            if (!_sources.Exists(s => string.Equals(s.Repo, repo, StringComparison.OrdinalIgnoreCase)))
            {
                _sources.Add((repo, url, source));
            }
        }

        public string BuildEvidence()
        {
            var items = _sources.Take(5).Select(s => $"{s.Repo} ({s.Source})");
            var suffix = _sources.Count > 5 ? $" (+{_sources.Count - 5} more)" : string.Empty;
            var text = $"Found in GitHub: {string.Join(", ", items)}{suffix}";
            return text.Length <= 2000 ? text : text[..2000];
        }
    }
}
