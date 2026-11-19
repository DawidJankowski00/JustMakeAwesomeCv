using System.Globalization;
using Jmac.Endpoints;
using Jmac.Modules.Sync.Persistence;
using Jmac.SharedKernel.Contracts;
using Jmac.SharedKernel.Results;
using Jmac.SharedKernel.Users;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace Jmac.Modules.Sync.Features;

/// <summary>A page of changes; store <see cref="Token"/> and pass it as <c>since</c> next time.</summary>
public sealed record ChangesResponse(IReadOnlyList<SyncChange> Changes, string Token, bool HasMore);

internal static class SyncEndpoints
{
    public const int DefaultLimit = 500;
    public const int MaxLimit = 2000;

    public static RouteGroupBuilder MapSyncEndpoints(this RouteGroupBuilder api)
    {
        var sync = api.MapGroup("/sync").WithTags("Sync").RequireAuthorization();
        sync.MapGet("/changes", GetChangesAsync).WithName("GetChanges").Produces<ChangesResponse>()
            .WithSummary("Returns rows changed after the token (including deletions) for offline clients.");
        return api;
    }

    private static async Task<IResult> GetChangesAsync(
        string? since,
        int? limit,
        SyncDbContext db,
        IEnumerable<ISyncSource> sources,
        ICurrentUser currentUser,
        CancellationToken cancellationToken)
    {
        ulong token = 0;
        if (!string.IsNullOrEmpty(since) && !ulong.TryParse(since, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out token))
        {
            return Error.Validation("sync_token_invalid", "The sync token is not valid.").ToProblem();
        }

        var take = Math.Clamp(limit ?? DefaultLimit, 1, MaxLimit);
        var userId = currentUser.RequiredUserId;
        var upTo = await db.GetCommittedRowVersionAsync(cancellationToken);

        var changes = new List<SyncChange>();
        foreach (var source in sources)
        {
            changes.AddRange(await source.GetChangesAsync(userId, token, upTo, take + 1, cancellationToken));
        }

        var page = changes.OrderBy(c => c.RowVersion).Take(take).ToList();
        var hasMore = changes.Count > take;
        var next = hasMore ? page[^1].RowVersion : Math.Max(token, upTo);

        return TypedResults.Ok(new ChangesResponse(page, next.ToString("x16", CultureInfo.InvariantCulture), hasMore));
    }
}
