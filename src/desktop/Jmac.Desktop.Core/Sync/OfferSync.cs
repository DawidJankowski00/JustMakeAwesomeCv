using Jmac.Desktop.Core.Offers;
using Jmac.Desktop.Core.Platform;
using Jmac.Desktop.Core.Settings;
using Jmac.Desktop.Core.Users;
using Jmac.SharedKernel.Urls;
using OfferSource = Jmac.Desktop.Core.Offers.OfferSource;

namespace Jmac.Desktop.Core.Sync;

/// <summary>
/// Offline-first offers. A change is made on this computer at once (the list shows it) and queued; a sync
/// sends the queue in order, then pulls what changed on the server since the last sync.
/// <list type="bullet">
/// <item>New offers get their ID here (UUIDv7) and keep one idempotency key, so a retry after a lost answer
/// never saves an offer twice.</item>
/// <item>Stage: the later change wins. A change refused because the offer changed elsewhere is sent again
/// on the latest version (the API keeps the stage history, so nothing is lost).</item>
/// <item>An offer added here that was already saved (the same posting), a change of an offer deleted
/// elsewhere, or a change the API refuses is dropped with the offer's other waiting changes and reported;
/// after a refusal the local copy is read again from the server, so it never keeps a state the server
/// does not have.</item>
/// <item>Offers with changes still waiting keep their local state when the server's version arrives.</item>
/// </list>
/// One sync runs at a time.
/// </summary>
public sealed class OfferSync(
    IOfferStore store,
    IPendingChanges queue,
    IOfferClient client,
    ISyncFeed feed,
    ISettingsStore settings,
    INetworkStatus network,
    TimeProvider time) : IDisposable
{
    /// <summary>Where the change feed continues (cleared with the local copy).</summary>
    public const string TokenKey = "sync.offers.token";

    /// <summary>The API's problem code for an offer ID that is already used.</summary>
    public const string OfferIdTaken = "offer_id_taken";

    private readonly SemaphoreSlim _running = new(1, 1);

    public void Dispose() => _running.Dispose();

    /// <summary>
    /// Saves a new offer on this computer and queues it. The idempotency key (and the offer's ID, when it has one)
    /// may come from an attempt whose answer was lost, so sending the queued copy cannot save it twice.
    /// </summary>
    public async Task<OfferDetail> CreateLocallyAsync(NewOffer offer, Guid idempotencyKey, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(offer);
        var now = time.GetUtcNow();
        var id = offer.Id ?? Guid.CreateVersion7(now);
        var source = OfferUrl.TryParse(offer.Url, out var url) && Enum.TryParse<OfferSource>(url!.Source.ToString(), out var known)
            ? known
            : OfferSource.Manual;
        var summary = new OfferSummary(
            id, offer.Title, offer.Company, offer.Location, offer.WorkMode, source, offer.Url, offer.Stage,
            offer.Stage == StageId.Saved ? null : now, null, null, null, null, null, null, now, now);
        var detail = new OfferDetail(summary, null, null, offer.DescriptionText, null, null, null, ETag: null);

        await store.SaveAsync(detail, cancellationToken);
        await queue.AddAsync(
            new PendingChange(Guid.CreateVersion7(now), PendingKind.CreateOffer, id, offer with { Id = id }, null, idempotencyKey, now),
            cancellationToken);
        return detail;
    }

    /// <summary>Changes the stage on this computer and queues the change.</summary>
    /// <exception cref="OfferNotFoundException">The offer is not in the local copy.</exception>
    public async Task<OfferDetail> ChangeStageLocallyAsync(Guid offerId, StageId stage, CancellationToken cancellationToken)
    {
        var local = await store.GetOfferAsync(offerId, cancellationToken) ?? throw new OfferNotFoundException();
        var now = time.GetUtcNow();
        var updated = local with
        {
            Summary = local.Summary with
            {
                Stage = stage,
                AppliedAt = local.Summary.AppliedAt ?? (stage == StageId.Saved ? null : now),
                UpdatedAt = now,
            },
        };
        await store.SaveAsync(updated, cancellationToken);
        await queue.AddAsync(
            new PendingChange(Guid.CreateVersion7(now), PendingKind.ChangeStage, offerId, null, stage, Guid.CreateVersion7(now), now),
            cancellationToken);
        return updated;
    }

    /// <summary>Sends the waiting changes, then pulls the server's changes.</summary>
    /// <exception cref="SessionExpiredException">The session ended (sign in again; nothing waiting is lost).</exception>
    public async Task<SyncResult> SyncAsync(CancellationToken cancellationToken)
    {
        if (!network.IsOnline)
        {
            return await ResultAsync(SyncOutcome.Offline, [], cancellationToken);
        }

        await _running.WaitAsync(cancellationToken);
        var problems = new List<SyncProblem>();
        try
        {
            await PushAsync(problems, cancellationToken);
            await PullAsync(cancellationToken);
            return await ResultAsync(SyncOutcome.Synced, problems, cancellationToken);
        }
        catch (ApiUnavailableException)
        {
            return await ResultAsync(SyncOutcome.Unavailable, problems, cancellationToken);
        }
        finally
        {
            _running.Release();
        }
    }

    private async Task PushAsync(List<SyncProblem> problems, CancellationToken cancellationToken)
    {
        // An offer whose change could not be sent keeps its later changes waiting (they depend on it).
        var blocked = new HashSet<Guid>();
        var dropped = new HashSet<Guid>();
        foreach (var change in await queue.GetAsync(cancellationToken))
        {
            if (blocked.Contains(change.OfferId) || dropped.Contains(change.OfferId))
            {
                continue;
            }

            try
            {
                var saved = change.Kind == PendingKind.CreateOffer
                    ? await CreateOnServerAsync(change, cancellationToken)
                    : await ChangeStageOnServerAsync(change, cancellationToken);
                await queue.CompleteAsync(change.Id, cancellationToken);
                await store.SaveAsync(saved, cancellationToken);
            }
            catch (DuplicateOfferException duplicate)
            {
                problems.Add(new SyncProblem(SyncProblemKind.Duplicate, change.OfferId, change.Offer?.Title ?? string.Empty, duplicate.ExistingOfferId));
                await queue.DiscardForOfferAsync(change.OfferId, cancellationToken);
                await store.RemoveAsync(change.OfferId, cancellationToken);
                dropped.Add(change.OfferId);
            }
            catch (OfferNotFoundException)
            {
                var title = (await store.GetOfferAsync(change.OfferId, cancellationToken))?.Summary.Title ?? string.Empty;
                problems.Add(new SyncProblem(SyncProblemKind.Deleted, change.OfferId, title));
                await queue.DiscardForOfferAsync(change.OfferId, cancellationToken);
                await store.RemoveAsync(change.OfferId, cancellationToken);
                dropped.Add(change.OfferId);
            }
            catch (OfferChangedException)
            {
                // Changed elsewhere again between the two attempts: the next sync tries once more.
                blocked.Add(change.OfferId);
            }
            catch (ApiRejectedException)
            {
                var title = change.Offer?.Title ?? (await store.GetOfferAsync(change.OfferId, cancellationToken))?.Summary.Title ?? string.Empty;
                problems.Add(new SyncProblem(SyncProblemKind.Refused, change.OfferId, title));
                await queue.DiscardForOfferAsync(change.OfferId, cancellationToken);
                await store.RemoveAsync(change.OfferId, cancellationToken);
                dropped.Add(change.OfferId);

                // The local copy had the refused change: the pull reads everything again (the offer comes back
                // as the server has it, unless it was never saved there).
                await settings.SetAsync(TokenKey, null, cancellationToken);
            }
        }
    }

    /// <summary>
    /// Creates the offer with its own ID. The answer to an earlier attempt may have been lost: when the server
    /// already has an offer with this ID (the idempotency key may have expired), it was saved before and the
    /// server's copy is used. The API checks the ID before the link, so this offer is never its own duplicate.
    /// </summary>
    private async Task<OfferDetail> CreateOnServerAsync(PendingChange change, CancellationToken cancellationToken)
    {
        try
        {
            return await client.CreateAsync(change.Offer!, change.IdempotencyKey, cancellationToken);
        }
        catch (ApiRejectedException refused) when (refused.Code == OfferIdTaken)
        {
            return await client.GetOfferAsync(change.OfferId, cancellationToken);
        }
    }

    /// <summary>The later change wins: on a version conflict the change is sent again on the latest version.</summary>
    private async Task<OfferDetail> ChangeStageOnServerAsync(PendingChange change, CancellationToken cancellationToken)
    {
        var eTag = (await store.GetOfferAsync(change.OfferId, cancellationToken))?.ETag
            ?? (await client.GetOfferAsync(change.OfferId, cancellationToken)).ETag
            ?? throw new ApiRejectedException(null, "The API sent no version of the offer.");
        try
        {
            return await client.ChangeStageAsync(change.OfferId, change.Stage!.Value, eTag, cancellationToken);
        }
        catch (OfferChangedException)
        {
            var latest = await client.GetOfferAsync(change.OfferId, cancellationToken);
            return await client.ChangeStageAsync(
                change.OfferId,
                change.Stage!.Value,
                latest.ETag ?? throw new ApiRejectedException(null, "The API sent no version of the offer."),
                cancellationToken);
        }
    }

    private async Task PullAsync(CancellationToken cancellationToken)
    {
        if ((await store.GetStagesAsync(cancellationToken)).Count == 0)
        {
            await store.SaveStagesAsync(await client.GetStagesAsync(cancellationToken), cancellationToken);
        }

        var token = await settings.GetAsync(TokenKey, cancellationToken);
        ChangesPage page;
        do
        {
            try
            {
                page = await feed.GetChangesAsync(token, cancellationToken);
            }
            catch (ApiRejectedException) when (token is not null)
            {
                // The token is no longer valid (e.g. the server's data was restored): read everything again.
                token = null;
                page = await feed.GetChangesAsync(token, cancellationToken);
            }

            var waiting = (await queue.GetAsync(cancellationToken)).Select(c => c.OfferId).ToHashSet();
            foreach (var remote in page.Offers.Where(o => !waiting.Contains(o.Id)))
            {
                if (remote.Offer is { } offer)
                {
                    await store.SaveAsync(offer, cancellationToken);
                }
                else
                {
                    await store.RemoveAsync(remote.Id, cancellationToken);
                }
            }

            token = page.Token;
            await settings.SetAsync(TokenKey, token, cancellationToken);
        }
        while (page.HasMore);
    }

    private async Task<SyncResult> ResultAsync(SyncOutcome outcome, IReadOnlyList<SyncProblem> problems, CancellationToken cancellationToken)
    {
        var changes = await queue.GetAsync(cancellationToken);
        return new SyncResult(outcome, changes.Count, problems);
    }
}
