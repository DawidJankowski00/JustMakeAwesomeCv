using Jmac.Desktop.Core.Offers;
using Refit;

namespace Jmac.Desktop.Infrastructure.Api;

public sealed record TailorRequestDto(Guid? BaseCvId = null, string? Language = null);

public sealed record MatchDto(int? Score, IReadOnlyList<string> Matched, IReadOnlyList<string> Missing, IReadOnlyList<string> NiceToHaveMissing);

/// <summary>The part of the tailoring answer the desktop app shows (the tailored CV is reviewed in the web app).</summary>
public sealed record TailoringMatchDto(MatchDto? Match);

/// <summary>The API's AI.</summary>
public interface IAiApi
{
    [Post("/api/v1/ai/offers/{offerId}/tailor-cv")]
    Task<TailoringMatchDto> TailorAsync(Guid offerId, [Body] TailorRequestDto request, CancellationToken cancellationToken);
}

/// <summary>
/// The match of an offer: the server's tailoring (it chooses facts from the profile library and scores the match); the
/// desktop app shows the score and what matches and what is missing. 429 (the AI's limit) counts as "try later".
/// </summary>
internal sealed class MatchClient(IAiApi api) : IOfferMatching
{
    public async Task<OfferMatch> MatchAsync(Guid offerId, CancellationToken cancellationToken)
    {
        var answer = await FilesClient.CallAsync(() => api.TailorAsync(offerId, new TailorRequestDto(), cancellationToken), cancellationToken);
        return answer.Match is { } match
            ? new OfferMatch(match.Score, match.Matched, [.. match.Missing, .. match.NiceToHaveMissing])
            : new OfferMatch(null, [], []);
    }
}
