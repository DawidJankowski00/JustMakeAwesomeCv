using System.Globalization;
using Jmac.Desktop.Core.Offers;
using Jmac.Desktop.Core.Sync;
using Jmac.Desktop.Core.Users;
using Jmac.SharedKernel.Urls;

namespace Jmac.Desktop.Core.Tests;

/// <summary>
/// The API's offer rules in memory: row versions as ETags, idempotency keys, client IDs, duplicate links,
/// tombstones and a paged change feed (a small page, so paging is used).
/// </summary>
internal sealed class FakeServer
{
    public const int PageSize = 3;

    private readonly Dictionary<Guid, (OfferDetail Answer, Guid OfferId)> _idempotency = [];
    private ulong _rowVersion;

    public Dictionary<Guid, Row> Rows { get; } = [];

    public IEnumerable<OfferDetail> Live => Rows.Values.Where(r => !r.Deleted).Select(r => r.Offer);

    public int Creates { get; private set; }

    public sealed record Row(OfferDetail Offer, ulong Version, bool Deleted);

    public OfferDetail Create(NewOffer offer, Guid idempotencyKey)
    {
        if (_idempotency.TryGetValue(idempotencyKey, out var replay))
        {
            return replay.Answer;
        }

        // The same order as the API: the link first, then the ID.
        if (OfferUrl.TryParse(offer.Url, out var url)
            && Live.FirstOrDefault(o => OfferUrl.TryParse(o.Summary.SourceUrl, out var other) && other!.Normalized == url!.Normalized) is { } existing)
        {
            throw new DuplicateOfferException(existing.Summary.Id);
        }

        var id = offer.Id ?? Guid.CreateVersion7();
        if (Rows.ContainsKey(id))
        {
            throw new ApiRejectedException("offer_id_taken", "409");
        }

        var summary = OfferData.Summary(offer.Title, offer.Company, offer.Stage) with { Id = id, SourceUrl = offer.Url };
        var saved = Save(OfferData.Detail(summary));
        _idempotency[idempotencyKey] = (saved, id);
        Creates++;
        return saved;
    }

    public OfferDetail Get(Guid id) =>
        Rows.TryGetValue(id, out var row) && !row.Deleted ? row.Offer : throw new OfferNotFoundException();

    public OfferDetail ChangeStage(Guid id, StageId stage, string eTag)
    {
        var current = Get(id);
        if (current.ETag != eTag)
        {
            throw new OfferChangedException();
        }

        return Save(current with { Summary = current.Summary with { Stage = stage } });
    }

    /// <summary>Adds a note after the notes, like the API: a repeated request (the same key) adds nothing more.</summary>
    public OfferDetail AppendNote(Guid id, string note, Guid idempotencyKey)
    {
        if (_idempotency.TryGetValue(idempotencyKey, out var replay))
        {
            return replay.Answer;
        }

        var current = Get(id);
        var notes = OfferSync.WithNote(current.Notes, note);
        if (notes.Length > OfferSync.MaxNotesLength)
        {
            throw new ApiRejectedException("notes_full", "409");
        }

        var saved = Save(current with { Notes = notes });
        _idempotency[idempotencyKey] = (saved, id);
        return saved;
    }

    /// <summary>Another device (the web app) deletes the offer.</summary>
    public void Delete(Guid id)
    {
        if (Rows.TryGetValue(id, out var row) && !row.Deleted)
        {
            Rows[id] = row with { Version = ++_rowVersion, Deleted = true };
        }
    }

    /// <summary>The idempotency records expire.</summary>
    public void ForgetIdempotencyKeys() => _idempotency.Clear();

    public ChangesPage Changes(string? since)
    {
        var from = since is null ? 0UL : ulong.Parse(since, CultureInfo.InvariantCulture);
        var changed = Rows.Values.Where(r => r.Version > from).OrderBy(r => r.Version).ToList();
        var page = changed.Take(PageSize).ToList();
        var token = page.Count == 0 ? from : page[^1].Version;
        return new ChangesPage(
            [.. page.Select(r => new RemoteOffer(r.Offer.Summary.Id, r.Deleted ? null : r.Offer))],
            token.ToString(CultureInfo.InvariantCulture),
            changed.Count > page.Count);
    }

    private OfferDetail Save(OfferDetail offer)
    {
        var version = ++_rowVersion;
        var saved = offer with { ETag = $"\"{version}\"" };
        Rows[offer.Summary.Id] = new Row(saved, version, Deleted: false);
        return saved;
    }
}

/// <summary>What happens to one request on its way to the server.</summary>
internal enum Fault
{
    None,

    /// <summary>The request never arrives.</summary>
    LostRequest,

    /// <summary>The server does the work, but the answer never arrives.</summary>
    LostAnswer,
}

/// <summary>One device's connection to the server, with faults chosen per request.</summary>
internal sealed class ServerLink(FakeServer server) : IOfferClient, ISyncFeed
{
    public Func<string, Fault> Faults { get; set; } = _ => Fault.None;

    /// <summary>Requests starting with the prefix wait for the gate (a slow request; cancelling it ends the wait).</summary>
    public (string Prefix, TaskCompletionSource Gate)? Hold { get; set; }

    public List<string> Calls { get; } = [];

    public Task<IReadOnlyList<Stage>> GetStagesAsync(CancellationToken cancellationToken) =>
        Call<IReadOnlyList<Stage>>("stages", () => OfferData.Stages, cancellationToken);

    public Task<IReadOnlyList<OfferSummary>> GetOffersAsync(CancellationToken cancellationToken) =>
        Call<IReadOnlyList<OfferSummary>>("list", () => [.. server.Live.Select(o => o.Summary)], cancellationToken);

    public Task<OfferDetail> GetOfferAsync(Guid id, CancellationToken cancellationToken) =>
        Call($"get:{id}", () => server.Get(id), cancellationToken);

    public Task<OfferDetail> ChangeStageAsync(Guid id, StageId stage, string eTag, CancellationToken cancellationToken) =>
        Call($"stage:{id}:{stage}:{eTag}", () => server.ChangeStage(id, stage, eTag), cancellationToken);

    public Task<OfferDetail> AppendNoteAsync(Guid id, string note, Guid idempotencyKey, CancellationToken cancellationToken) =>
        Call($"note:{id}:{idempotencyKey}", () => server.AppendNote(id, note, idempotencyKey), cancellationToken);

    public Task<OfferDetail> CreateAsync(NewOffer offer, Guid idempotencyKey, CancellationToken cancellationToken) =>
        Call($"create:{offer.Id}:{idempotencyKey}", () => server.Create(offer, idempotencyKey), cancellationToken);

    public Task<DuplicateCheck> FindDuplicatesAsync(string? url, string? company, string? title, CancellationToken cancellationToken) =>
        Call("duplicates", () => DuplicateCheck.None, cancellationToken);

    public Task<ChangesPage> GetChangesAsync(string? since, CancellationToken cancellationToken) =>
        Call($"changes:{since}", () => server.Changes(since), cancellationToken);

    private Task<T> Call<T>(string call, Func<T> answer, CancellationToken cancellationToken)
    {
        Calls.Add(call);
        return Hold is { } hold && call.StartsWith(hold.Prefix, StringComparison.Ordinal)
            ? HeldAsync(hold.Gate, call, answer, cancellationToken)
            : Answer(call, answer);
    }

    private async Task<T> HeldAsync<T>(TaskCompletionSource gate, string call, Func<T> answer, CancellationToken cancellationToken)
    {
        await gate.Task.WaitAsync(cancellationToken);
        return await Answer(call, answer);
    }

    private Task<T> Answer<T>(string call, Func<T> answer)
    {
        var fault = Faults(call);
        if (fault == Fault.LostRequest)
        {
            return Task.FromException<T>(new ApiUnavailableException("The request was lost."));
        }

        try
        {
            var result = answer();
            return fault == Fault.LostAnswer
                ? Task.FromException<T>(new ApiUnavailableException("The answer was lost."))
                : Task.FromResult(result);
        }
        catch (Exception refused) when (fault == Fault.LostAnswer)
        {
            // The refusal is lost too: the device only sees that the server could not be reached.
            return Task.FromException<T>(new ApiUnavailableException("The answer was lost.", refused));
        }
        catch (Exception refused)
        {
            return Task.FromException<T>(refused);
        }
    }
}

/// <summary>A desktop app: its own local copy, queue, sync position and network.</summary>
internal sealed class Device : IDisposable
{
    public Device(FakeServer server, TimeProvider? time = null)
    {
        Link = new ServerLink(server);
        Sync = new OfferSync(Store, Queue, Link, Link, Settings, Network, time ?? TimeProvider.System);
    }

    public MemoryOfferStore Store { get; } = new();

    public MemoryPendingChanges Queue { get; } = new();

    public MemorySettingsStore Settings { get; } = new();

    public FakeNetwork Network { get; } = new();

    public ServerLink Link { get; }

    public OfferSync Sync { get; }

    public void Dispose() => Sync.Dispose();
}
