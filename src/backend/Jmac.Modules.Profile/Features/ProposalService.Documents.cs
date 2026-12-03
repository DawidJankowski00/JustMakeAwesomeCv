using System.Text.Json;
using Jmac.Modules.Profile.Domain;
using Jmac.SharedKernel.Contracts;
using Jmac.SharedKernel.Results;
using Microsoft.EntityFrameworkCore;

namespace Jmac.Modules.Profile.Features;

/// <summary>
/// Proposals from a CV or LinkedIn PDF: the entries the model (or Claude) read, kept only when their quote and facts
/// are in the text (<see cref="CheckedDocument"/>), skills only from the catalogue, each marked against the library.
/// </summary>
internal sealed partial class ProposalService
{
    public const string SourceDocument = "document";

    public DocumentPrompt DocumentPrompt(DocumentPromptRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        return documentReader.Prompt(request.Text);
    }

    public async Task<Result<ProposeFromDocumentResponse>> ProposeFromDocumentAsync(
        ProposeFromDocumentRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        var reading = await documentReader.ReadAsync(request.Text, cancellationToken);
        if (!reading.IsSuccess)
        {
            return reading.Error;
        }

        return await ProposeFromTextAsync(request.Source, request.Text, reading.Value.Entries, reading.Value.Language, autoSave: true, cancellationToken);
    }

    public async Task<Result<ProposeFromDocumentResponse>> ProposeFromEntriesAsync(
        ProposeFromEntriesRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (request.PromptVersion is { } version && version != documentReader.PromptVersion)
        {
            return Error.Validation("ai_prompt_outdated", $"The answer is for {version}; the current prompt is {documentReader.PromptVersion}.");
        }

        return await ProposeFromTextAsync(request.Source, request.Text, request.Entries, request.Language, request.AutoSave, cancellationToken);
    }

    private async Task<ProposeFromDocumentResponse> ProposeFromTextAsync(
        string source, string text, IReadOnlyList<DocumentEntry> entries, string? language, bool autoSave, CancellationToken cancellationToken)
    {
        var document = new CheckedDocument(text);
        var lang = document.Language(language);
        source = source.Trim();
        var userId = currentUser.RequiredUserId;
        var now = time.GetUtcNow();
        var settings = await db.ProposalSettings.AsNoTracking().FirstOrDefaultAsync(cancellationToken);
        var autoSaveNew = autoSave && (settings?.AutoSaveNew ?? false);

        var refused = new List<RefusedEntry>();
        var checkedEntries = new List<CheckedEntry>();
        foreach (var entry in entries.Take(DocumentLimits.MaxEntries))
        {
            var (ok, reason) = document.Check(entry);
            if (ok is null)
            {
                refused.Add(new RefusedEntry(entry.Kind, Truncate(entry.Name, 200), reason!));
            }
            else
            {
                checkedEntries.Add(ok);
            }
        }

        var pendingKeys = new HashSet<string>(
            await db.Proposals.AsNoTracking().Where(p => p.Status == ProposalStatus.Pending).Select(p => p.DedupKey).ToListAsync(cancellationToken),
            StringComparer.OrdinalIgnoreCase);
        var state = new DocumentRun(source, userId, now, autoSaveNew, pendingKeys);

        var skillNames = checkedEntries.Where(e => e.Kind == DocumentEntryKinds.Skill).Select(e => e.Name).ToList();
        var catalogue = await catalog.MatchAsync(skillNames, cancellationToken);
        var unknownSkills = skillNames.Where(n => !catalogue.ContainsKey(n)).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        var existingSkills = await LoadExistingSkillsAsync(cancellationToken);
        var existingProjects = await LoadExistingProjectsAsync(cancellationToken);
        var existingExperiences = await LoadExistingExperiencesAsync(cancellationToken);
        var existingCertifications = await db.Certifications.AsNoTracking()
            .Select(c => new ProposalMatcher.ExistingCertification(c.Id, c.Name, c.Issuer, c.Date, c.CredentialUrl)).ToListAsync(cancellationToken);
        var existingEducation = await db.Educations.AsNoTracking()
            .Select(e => new ProposalMatcher.ExistingEducation(e.Id, e.Degree, e.School, e.Start, e.End, e.Location, e.Description)).ToListAsync(cancellationToken);
        var existingLanguages = await db.Languages.AsNoTracking()
            .Select(l => new ProposalMatcher.ExistingLanguage(l.Id, l.Name, l.Level)).ToListAsync(cancellationToken);

        foreach (var entry in checkedEntries)
        {
            switch (entry.Kind)
            {
                case DocumentEntryKinds.Skill when catalogue.TryGetValue(entry.Name, out var skill):
                    {
                        var outcome = ProposalMatcher.MatchSkill(skill.Id, skill.Name, existingSkills);
                        var proposal = await AddDocumentProposalAsync(state, entry, ProposalKind.Skill, outcome, SkillDedupKey(skill.Id), skill.Name,
                            new SkillProposalPayload(skill.Id, skill.Name, Category: null, Note: null), cancellationToken);
                        if (proposal?.SavedEntryId is { } saved)
                        {
                            existingSkills.Add(new ProposalMatcher.ExistingSkill(saved, skill.Id, Skill.ToSlug(skill.Name), skill.Name, Skill.ToAliasKey(skill.Name)));
                        }

                        break;
                    }

                case DocumentEntryKinds.Project:
                    {
                        var payload = new ProjectProposalPayload(
                            entry.Name, entry.Link,
                            lang == "pl" ? entry.Description : null,
                            lang == "en" ? entry.Description : null,
                            entry.Tech, IsPublic: false,
                            [.. entry.Bullets.Select(b => new ProjectProposalElementPayload(
                                lang == "pl" ? b : null, lang == "en" ? b : null, ProjectElementKind.Feature, SourceDocument, Truncate(entry.Quote, 300)))]);
                        var outcome = ProposalMatcher.MatchProject(payload, existingProjects);
                        var proposal = await AddDocumentProposalAsync(state, entry, ProposalKind.Project, outcome,
                            $"doc:project:{ProposalMatcher.NormalizeName(entry.Name)}", entry.Name, payload, cancellationToken);
                        if (proposal?.SavedEntryId is { } saved)
                        {
                            existingProjects.Add(new ProposalMatcher.ExistingProject(saved, payload.Name, payload.Link, GitHubLink.Normalize(payload.Link),
                                payload.DescriptionPl, payload.DescriptionEn, payload.Tech, [.. payload.Elements.Select(e => ProposalMatcher.NormalizeElement(e.TextEn, e.TextPl))]));
                        }

                        break;
                    }

                case DocumentEntryKinds.Experience:
                    {
                        var payload = new ExperienceProposalPayload(
                            entry.Name, entry.Organization!, entry.Location, entry.Start, entry.End, entry.Tech,
                            [.. entry.Bullets.Select(b => new ExperienceBulletPayload(lang == "pl" ? b : null, lang == "en" ? b : null))]);
                        var outcome = ProposalMatcher.MatchExperience(payload, existingExperiences);
                        var proposal = await AddDocumentProposalAsync(state, entry, ProposalKind.Experience, outcome,
                            $"doc:experience:{ProposalMatcher.NormalizeName(entry.Name)}|{ProposalMatcher.NormalizeName(entry.Organization)}",
                            $"{entry.Name}, {entry.Organization}", payload, cancellationToken);
                        if (proposal?.SavedEntryId is { } saved)
                        {
                            existingExperiences.Add(new ProposalMatcher.ExistingExperience(saved, payload.Role, payload.Company, payload.Location, payload.Start,
                                payload.End, payload.Tech, [.. payload.Bullets.Select(b => ProposalMatcher.NormalizeElement(b.TextEn, b.TextPl))]));
                        }

                        break;
                    }

                case DocumentEntryKinds.Certification:
                    {
                        var payload = new CertificationProposalPayload(entry.Name, entry.Organization, entry.Start, entry.Link);
                        var outcome = ProposalMatcher.MatchCertification(payload, existingCertifications);
                        var proposal = await AddDocumentProposalAsync(state, entry, ProposalKind.Certification, outcome,
                            $"doc:certification:{ProposalMatcher.NormalizeName(entry.Name)}", entry.Name, payload, cancellationToken);
                        if (proposal?.SavedEntryId is { } saved)
                        {
                            existingCertifications.Add(new ProposalMatcher.ExistingCertification(saved, payload.Name, payload.Issuer, payload.Date, payload.CredentialUrl));
                        }

                        break;
                    }

                case DocumentEntryKinds.Education:
                    {
                        var payload = new EducationProposalPayload(entry.Name, entry.Organization, entry.Start, entry.End, entry.Location, entry.Description);
                        var outcome = ProposalMatcher.MatchEducation(payload, existingEducation);
                        var proposal = await AddDocumentProposalAsync(state, entry, ProposalKind.Education, outcome,
                            $"doc:education:{ProposalMatcher.NormalizeName(entry.Name)}|{ProposalMatcher.NormalizeName(entry.Organization)}",
                            entry.Organization is null ? entry.Name : $"{entry.Name}, {entry.Organization}", payload, cancellationToken);
                        if (proposal?.SavedEntryId is { } saved)
                        {
                            existingEducation.Add(new ProposalMatcher.ExistingEducation(saved, payload.Degree, payload.School, payload.Start, payload.End, payload.Location, payload.Description));
                        }

                        break;
                    }

                case DocumentEntryKinds.Language:
                    {
                        var payload = new LanguageProposalPayload(entry.Name, entry.Level);
                        var outcome = ProposalMatcher.MatchLanguage(payload, existingLanguages);
                        var proposal = await AddDocumentProposalAsync(state, entry, ProposalKind.Language, outcome,
                            $"doc:language:{ProposalMatcher.NormalizeName(entry.Name)}", entry.Name, payload, cancellationToken);
                        if (proposal?.SavedEntryId is { } saved)
                        {
                            existingLanguages.Add(new ProposalMatcher.ExistingLanguage(saved, payload.Name, payload.Level));
                        }

                        break;
                    }
            }
        }

        await db.SaveChangesAsync(cancellationToken);
        return new ProposeFromDocumentResponse(
            source, lang, [.. state.Created.Select(ToResponse)], [.. state.AutoSaved.Select(ToResponse)],
            state.SkippedIdentical, state.SkippedPending, refused, unknownSkills, []);
    }

    /// <summary>Adds one proposal (or counts it as identical or already waiting); a new one is saved at once only when the user chose so.</summary>
    private async Task<ProfileProposal?> AddDocumentProposalAsync<T>(
        DocumentRun run, CheckedEntry entry, ProposalKind kind, MatchOutcome outcome, string dedupKey, string title, T payload, CancellationToken cancellationToken)
    {
        if (outcome.IsIdentical)
        {
            run.SkippedIdentical++;
            return null;
        }

        if (!run.PendingKeys.Add(dedupKey))
        {
            run.SkippedPending++;
            return null;
        }

        var proposal = new ProfileProposal(
            ids.NewId(), run.UserId, kind, outcome.Match, outcome.MatchedEntryId, outcome.MatchedEntryName,
            SourceDocument, Truncate(run.Source, 200) ?? run.Source, null, Truncate(title, 300) ?? title,
            Truncate($"\"{entry.Quote}\"", 2000) ?? entry.Quote, JsonSerializer.Serialize(payload, Json), warningsJson: null, dedupKey);
        db.Proposals.Add(proposal);

        if (run.AutoSaveNew && outcome.Match == ProposalMatch.New && await SaveDocumentEntryAsync(proposal, run.UserId, cancellationToken) is { } saved)
        {
            proposal.MarkAutoSaved(saved, run.Now);
            run.AutoSaved.Add(proposal);
        }
        else
        {
            run.Created.Add(proposal);
        }

        return proposal;
    }

    /// <summary>Adds the entry of an approved proposal to the library; null when its payload cannot be read.</summary>
    private async Task<Guid?> SaveDocumentEntryAsync(ProfileProposal proposal, Guid userId, CancellationToken cancellationToken)
    {
        switch (proposal.Kind)
        {
            case ProposalKind.Skill when Deserialize<SkillProposalPayload>(proposal.PayloadJson) is { SkillId: { } skillId }:
                {
                    var userSkill = await db.UserSkills.FirstOrDefaultAsync(s => s.SkillId == skillId, cancellationToken)
                        ?? db.UserSkills.Local.FirstOrDefault(s => s.SkillId == skillId);
                    if (userSkill is null)
                    {
                        userSkill = new UserSkill(ids.NewId(), userId, skillId);
                        db.UserSkills.Add(userSkill);
                    }

                    return userSkill.Id;
                }

            case ProposalKind.Project when Deserialize<ProjectProposalPayload>(proposal.PayloadJson) is { } project:
                return AddProjectToLibrary(userId, project, await NextSortAsync(db.Projects.Select(p => (int?)p.SortOrder), db.Projects.Local.Select(p => p.SortOrder), cancellationToken)).Id;

            case ProposalKind.Experience when Deserialize<ExperienceProposalPayload>(proposal.PayloadJson) is { } payload:
                {
                    var experience = new Experience(ids.NewId(), userId);
                    experience.Update(payload.Role, payload.Company, payload.Location, payload.Start, payload.End, null, null, null, payload.Tech,
                        await NextSortAsync(db.Experiences.Select(e => (int?)e.SortOrder), db.Experiences.Local.Select(e => e.SortOrder), cancellationToken));
                    db.Experiences.Add(experience);
                    AddBullets(experience.Id, userId, payload.Bullets, 0);
                    return experience.Id;
                }

            case ProposalKind.Certification when Deserialize<CertificationProposalPayload>(proposal.PayloadJson) is { } payload:
                {
                    var certification = new Certification(ids.NewId(), userId);
                    certification.Update(payload.Name, payload.Issuer, payload.Date, payload.CredentialUrl, null,
                        await NextSortAsync(db.Certifications.Select(c => (int?)c.SortOrder), db.Certifications.Local.Select(c => c.SortOrder), cancellationToken));
                    db.Certifications.Add(certification);
                    return certification.Id;
                }

            case ProposalKind.Education when Deserialize<EducationProposalPayload>(proposal.PayloadJson) is { } payload:
                {
                    var education = new Education(ids.NewId(), userId);
                    education.Update(payload.Degree, payload.School, payload.Start, payload.End, payload.Location, payload.Description,
                        await NextSortAsync(db.Educations.Select(e => (int?)e.SortOrder), db.Educations.Local.Select(e => e.SortOrder), cancellationToken));
                    db.Educations.Add(education);
                    return education.Id;
                }

            case ProposalKind.Language when Deserialize<LanguageProposalPayload>(proposal.PayloadJson) is { } payload:
                {
                    var language = new SpokenLanguage(ids.NewId(), userId);
                    language.Update(payload.Name, payload.Level,
                        await NextSortAsync(db.Languages.Select(l => (int?)l.SortOrder), db.Languages.Local.Select(l => l.SortOrder), cancellationToken));
                    db.Languages.Add(language);
                    return language.Id;
                }

            default:
                return null;
        }
    }

    /// <summary>Fills what the matched entry does not have yet and adds missing bullets; nothing the user wrote is changed.</summary>
    private async Task<Result<bool>> MergeDocumentEntryAsync(ProfileProposal proposal, Guid targetId, Guid userId, CancellationToken cancellationToken)
    {
        switch (proposal.Kind)
        {
            case ProposalKind.Experience when Deserialize<ExperienceProposalPayload>(proposal.PayloadJson) is { } payload:
                {
                    var existing = await db.Experiences.FirstOrDefaultAsync(e => e.Id == targetId, cancellationToken);
                    if (existing is null)
                    {
                        return Error.NotFound("experience_not_found", "The matched position no longer exists.");
                    }

                    existing.Update(existing.Role, existing.Company, existing.Location ?? payload.Location, existing.Start ?? payload.Start,
                        existing.End ?? payload.End, existing.StartDate, existing.EndDate, existing.Summary, ProposalMatcher.MergeTech(existing.Tech, payload.Tech),
                        existing.SortOrder);
                    var bullets = await db.ExperienceBullets.Where(b => b.ExperienceId == existing.Id).ToListAsync(cancellationToken);
                    var known = bullets.Select(b => ProposalMatcher.NormalizeElement(b.TextEn, b.TextPl)).ToHashSet(StringComparer.Ordinal);
                    var missing = payload.Bullets.Where(b => known.Add(ProposalMatcher.NormalizeElement(b.TextEn, b.TextPl))).ToList();
                    AddBullets(existing.Id, userId, missing, bullets.Count == 0 ? 0 : bullets.Max(b => b.SortOrder) + 1);
                    return true;
                }

            case ProposalKind.Certification when Deserialize<CertificationProposalPayload>(proposal.PayloadJson) is { } payload:
                {
                    var existing = await db.Certifications.FirstOrDefaultAsync(c => c.Id == targetId, cancellationToken);
                    if (existing is null)
                    {
                        return Error.NotFound("certification_not_found", "The matched certificate no longer exists.");
                    }

                    existing.Update(existing.Name, existing.Issuer ?? payload.Issuer, existing.Date ?? payload.Date,
                        existing.CredentialUrl ?? payload.CredentialUrl, existing.ExpiresAt, existing.SortOrder);
                    return true;
                }

            case ProposalKind.Education when Deserialize<EducationProposalPayload>(proposal.PayloadJson) is { } payload:
                {
                    var existing = await db.Educations.FirstOrDefaultAsync(e => e.Id == targetId, cancellationToken);
                    if (existing is null)
                    {
                        return Error.NotFound("education_not_found", "The matched school no longer exists.");
                    }

                    existing.Update(existing.Degree, existing.School ?? payload.School, existing.Start ?? payload.Start, existing.End ?? payload.End,
                        existing.Location ?? payload.Location, existing.Description ?? payload.Description, existing.SortOrder);
                    return true;
                }

            case ProposalKind.Language when Deserialize<LanguageProposalPayload>(proposal.PayloadJson) is { } payload:
                {
                    var existing = await db.Languages.FirstOrDefaultAsync(l => l.Id == targetId, cancellationToken);
                    if (existing is null)
                    {
                        return Error.NotFound("language_not_found", "The matched language no longer exists.");
                    }

                    existing.Update(existing.Name, existing.Level ?? payload.Level, existing.SortOrder);
                    return true;
                }

            default:
                return Error.Validation("proposal_kind_unsupported", $"Proposal kind '{proposal.Kind}' cannot be merged.");
        }
    }

    private void AddBullets(Guid experienceId, Guid userId, IEnumerable<ExperienceBulletPayload> bullets, int firstOrder)
    {
        var order = firstOrder;
        foreach (var item in bullets.Where(b => !string.IsNullOrWhiteSpace(b.TextPl) || !string.IsNullOrWhiteSpace(b.TextEn)).Take(30))
        {
            var bullet = new ExperienceBullet(ids.NewId(), userId, experienceId);
            bullet.Update(item.TextPl, item.TextEn, order++);
            db.ExperienceBullets.Add(bullet);
        }
    }

    /// <summary>The next sort order after the saved entries and the ones added in this request.</summary>
    private static async Task<int> NextSortAsync(IQueryable<int?> saved, IEnumerable<int> added, CancellationToken cancellationToken)
    {
        var max = await saved.MaxAsync(cancellationToken) ?? -1;
        foreach (var order in added)
        {
            max = Math.Max(max, order);
        }

        return max + 1;
    }

    private async Task<List<ProposalMatcher.ExistingExperience>> LoadExistingExperiencesAsync(CancellationToken cancellationToken)
    {
        var experiences = await db.Experiences.AsNoTracking().ToListAsync(cancellationToken);
        var bullets = (await db.ExperienceBullets.AsNoTracking().ToListAsync(cancellationToken)).ToLookup(b => b.ExperienceId);
        return [.. experiences.Select(e => new ProposalMatcher.ExistingExperience(
            e.Id, e.Role, e.Company, e.Location, e.Start, e.End, e.Tech,
            [.. bullets[e.Id].Select(b => ProposalMatcher.NormalizeElement(b.TextEn, b.TextPl))]))];
    }

    private sealed class DocumentRun(string source, Guid userId, DateTimeOffset now, bool autoSaveNew, HashSet<string> pendingKeys)
    {
        public string Source { get; } = source;

        public Guid UserId { get; } = userId;

        public DateTimeOffset Now { get; } = now;

        public bool AutoSaveNew { get; } = autoSaveNew;

        public HashSet<string> PendingKeys { get; } = pendingKeys;

        public List<ProfileProposal> Created { get; } = [];

        public List<ProfileProposal> AutoSaved { get; } = [];

        public int SkippedIdentical { get; set; }

        public int SkippedPending { get; set; }
    }
}
