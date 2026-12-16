using System.Net;
using System.Text.Json;
using Jmac.Desktop.Core.Cvs;
using Jmac.Desktop.Core.Users;
using Refit;

namespace Jmac.Desktop.Infrastructure.Api;

public sealed record CvDraftSelectionDto(
    string? Title,
    string? Summary,
    IReadOnlyList<CvDraftSkillGroup> SkillGroups,
    IReadOnlyList<CvDraftPosition> Experiences,
    IReadOnlyList<CvDraftProject> Projects,
    IReadOnlyList<Guid> CertificationIds,
    IReadOnlyList<string> Notes);

public sealed record CreateCvDraftDto(CvDraftSelectionDto Selection, Guid? BaseCvId, string? Language);

public sealed record CvDraftMatchDto(int? Score, IReadOnlyList<string> Matched, IReadOnlyList<string> Missing, IReadOnlyList<string> NiceToHaveMissing);

public sealed record CvDraftTailoringDto(CvDraftMatchDto? Match, CvDraftSelectionDto Selection);

public sealed record CvDraftResponseDto(CvDraft Draft, CvDraftTailoringDto Tailoring);

public sealed record GenerateCvDto(CvDraftSelectionDto Selection, Guid? BaseCvId, string? Language, string? Name);

/// <summary>The API's CV drafts and generated CVs.</summary>
public interface ICvDraftApi
{
    [Post("/api/v1/ai/offers/{offerId}/tailor-cv/drafts")]
    Task<CvDraftResponseDto> CreateAsync(Guid offerId, [Body] CreateCvDraftDto request, CancellationToken cancellationToken);

    [Get("/api/v1/ai/offers/{offerId}/tailor-cv/drafts")]
    Task<IReadOnlyList<CvDraft>> GetAsync(Guid offerId, CancellationToken cancellationToken);

    [Post("/api/v1/ai/generated-cvs")]
    Task<GeneratedCv> GenerateAsync([Body] GenerateCvDto request, CancellationToken cancellationToken);
}

/// <summary>
/// CV drafts and generated CVs in the account. A refused proposal comes back with every reason the server gave (unknown IDs, the limits it
/// goes over, the sentences naming technologies outside the profile), so Claude can fix it.
/// </summary>
internal sealed class CvDraftClient(ICvDraftApi api) : ICvDraftClient, IGeneratedCvClient
{
    /// <summary>The refusals that say what is wrong with the proposal itself.</summary>
    private static readonly HashSet<string> ProposalCodes = new(StringComparer.Ordinal)
    {
        "tailoring_invalid_ids", "tailoring_too_long", "tailoring_unknown_technologies", "cv_selection_empty", "validation_failed",
    };

    /// <summary>The server's own limit of generated CVs. Other 429 answers mean "try again later", like a server error.</summary>
    private const string GeneratedLimit = "generated_cvs_limit";

    public async Task<CvDraftCreated> CreateAsync(Guid offerId, CvDraftProposal proposal, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(proposal);
        var request = new CreateCvDraftDto(
            Selection(proposal),
            proposal.BaseCvId,
            proposal.Language);
        var answer = await ProposeAsync(() => api.CreateAsync(offerId, request, cancellationToken), cancellationToken);

        var selection = answer.Tailoring.Selection;
        var match = answer.Tailoring.Match is { } found
            ? new CvDraftMatch(found.Score, found.Matched, [.. found.Missing, .. found.NiceToHaveMissing])
            : null;
        return new CvDraftCreated(
            answer.Draft,
            match,
            selection.Experiences.Count,
            selection.Experiences.Sum(e => e.BulletIds.Count),
            selection.Projects.Count,
            selection.SkillGroups.Sum(g => g.SkillIds.Count),
            selection.CertificationIds.Count);
    }

    public Task<IReadOnlyList<CvDraft>> GetAsync(Guid offerId, CancellationToken cancellationToken) =>
        FilesClient.CallAsync(() => api.GetAsync(offerId, cancellationToken), cancellationToken);

    public async Task<GeneratedCv> GenerateAsync(CvDraftProposal proposal, string? name, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(proposal);
        var request = new GenerateCvDto(Selection(proposal), proposal.BaseCvId, proposal.Language, name);
        try
        {
            return await ProposeAsync(() => api.GenerateAsync(request, cancellationToken), cancellationToken);
        }
        catch (ApiUnavailableException limited)
            when (limited.InnerException is ApiException { StatusCode: HttpStatusCode.TooManyRequests } problem && ApiFailures.ProblemCode(problem.Content) == GeneratedLimit)
        {
            throw new ApiRejectedException(GeneratedLimit, "Too many CVs were generated within an hour.", limited.InnerException);
        }
    }

    private static CvDraftSelectionDto Selection(CvDraftProposal proposal) =>
        new(proposal.Title, proposal.Summary, proposal.SkillGroups, proposal.Experiences, proposal.Projects, proposal.CertificationIds, proposal.Notes);

    /// <summary>Sends a proposal; a refusal of the proposal itself carries its reasons.</summary>
    private static async Task<T> ProposeAsync<T>(Func<Task<T>> send, CancellationToken cancellationToken)
    {
        try
        {
            return await FilesClient.CallAsync(send, cancellationToken);
        }
        catch (ApiRejectedException rejected)
            when (rejected.Code is { } code && ProposalCodes.Contains(code) && rejected.InnerException is ApiException { StatusCode: HttpStatusCode.BadRequest } problem)
        {
            throw new CvDraftRefusedException(code, Reasons(problem.Content), rejected.Message);
        }
    }

    /// <summary>The reasons of a Problem Details answer: the IDs, the limits, the sentences or the invalid fields.</summary>
    internal static List<string> Reasons(string? problem)
    {
        var reasons = new List<string>();
        if (string.IsNullOrEmpty(problem))
        {
            return reasons;
        }

        try
        {
            using var json = JsonDocument.Parse(problem);
            var root = json.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
            {
                return reasons;
            }

            if (root.TryGetProperty("invalidIds", out var ids) && ids.ValueKind == JsonValueKind.Array)
            {
                reasons.Add($"Not in the profile library, or not of its position or project: {string.Join(", ", ids.EnumerateArray().Select(id => id.ToString()))}.");
            }

            if (root.TryGetProperty("limits", out var limits) && limits.ValueKind == JsonValueKind.Array)
            {
                reasons.AddRange(limits.EnumerateArray().Select(limit => $"Too many {limit}."));
            }

            if (root.TryGetProperty("sentences", out var sentences) && sentences.ValueKind == JsonValueKind.Array)
            {
                reasons.AddRange(sentences.EnumerateArray()
                    .Where(sentence => sentence.ValueKind == JsonValueKind.Object)
                    .Select(sentence => $"The {Text(sentence, "field")} sentence \"{Text(sentence, "text")}\" names {Names(sentence)}, which the profile does not have."));
            }

            if (root.TryGetProperty("errors", out var errors) && errors.ValueKind == JsonValueKind.Object)
            {
                reasons.AddRange(errors.EnumerateObject().Select(error =>
                    $"{error.Name}: {string.Join(" ", error.Value.ValueKind == JsonValueKind.Array ? error.Value.EnumerateArray().Select(m => m.ToString()) : [error.Value.ToString()])}"));
            }
        }
        catch (JsonException)
        {
            // Not Problem Details: the code alone says what happened.
        }

        return reasons;
    }

    private static string Text(JsonElement element, string name) =>
        element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() ?? string.Empty : string.Empty;

    private static string Names(JsonElement sentence) =>
        sentence.TryGetProperty("technologies", out var names) && names.ValueKind == JsonValueKind.Array
            ? string.Join(", ", names.EnumerateArray().Select(name => name.ToString()))
            : "technologies";
}
