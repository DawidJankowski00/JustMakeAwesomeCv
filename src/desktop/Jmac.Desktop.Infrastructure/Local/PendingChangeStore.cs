using System.Text.Json;
using System.Text.Json.Serialization;
using Jmac.Desktop.Core.Offers;
using Jmac.Desktop.Core.Sync;
using Microsoft.EntityFrameworkCore;

namespace Jmac.Desktop.Infrastructure.Local;

/// <summary>A change made on this computer and not yet sent (the <c>PendingChanges</c> table).</summary>
public sealed class LocalPendingChange
{
    /// <summary>The order the changes were made in (sent in this order).</summary>
    public long Sequence { get; set; }

    public Guid Id { get; set; }

    public PendingKind Kind { get; set; }

    public Guid OfferId { get; set; }

    /// <summary>The new offer as JSON (creating an offer only).</summary>
    public string? Offer { get; set; }

    public StageId? Stage { get; set; }

    public Guid IdempotencyKey { get; set; }

    public DateTimeOffset CreatedAt { get; set; }

    /// <summary>The note added (adding a note only).</summary>
    public string? Note { get; set; }

    /// <summary>The reminder as JSON (adding a reminder or marking one done).</summary>
    public string? Reminder { get; set; }

    /// <summary>The CV as JSON (choosing a CV only; null when it is cleared).</summary>
    public string? Cv { get; set; }
}

[JsonSourceGenerationOptions(JsonSerializerDefaults.Web, UseStringEnumConverter = true)]
[JsonSerializable(typeof(NewOffer))]
[JsonSerializable(typeof(Reminder))]
[JsonSerializable(typeof(OfferCv))]
internal sealed partial class LocalJsonContext : JsonSerializerContext;

/// <summary>The changes waiting to be sent, in the local database next to the offers they change.</summary>
internal sealed class PendingChangeStore(IDbContextFactory<LocalDbContext> contexts) : IPendingChanges
{
    /// <summary>The kind a row was saved with, or <see cref="PendingKind.Unknown"/> for one this version does not know.</summary>
    public static PendingKind KindOf(string stored) =>
        Enum.TryParse<PendingKind>(stored, ignoreCase: false, out var kind) && Enum.IsDefined(kind) && !int.TryParse(stored, out _) ? kind : PendingKind.Unknown;

    public async Task AddAsync(PendingChange change, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(change);
        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        db.PendingChanges.Add(new LocalPendingChange
        {
            Id = change.Id,
            Kind = change.Kind,
            OfferId = change.OfferId,
            Offer = change.Offer is null ? null : JsonSerializer.Serialize(change.Offer, LocalJsonContext.Default.NewOffer),
            Stage = change.Stage,
            IdempotencyKey = change.IdempotencyKey,
            CreatedAt = change.CreatedAt,
            Note = change.Note,
            Reminder = change.Reminder is null ? null : JsonSerializer.Serialize(change.Reminder, LocalJsonContext.Default.Reminder),
            Cv = change.Cv is null ? null : JsonSerializer.Serialize(change.Cv, LocalJsonContext.Default.OfferCv),
        });
        await db.SaveChangesAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<PendingChange>> GetAsync(CancellationToken cancellationToken)
    {
        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        var rows = await db.PendingChanges.AsNoTracking().OrderBy(c => c.Sequence).ToListAsync(cancellationToken);

        // A newer version's change waits for that version: it is neither sent nor dropped here.
        return [.. rows.Where(c => c.Kind != PendingKind.Unknown).Select(c => new PendingChange(
            c.Id,
            c.Kind,
            c.OfferId,
            c.Offer is null ? null : JsonSerializer.Deserialize(c.Offer, LocalJsonContext.Default.NewOffer),
            c.Stage,
            c.IdempotencyKey,
            c.CreatedAt,
            c.Note,
            c.Reminder is null ? null : JsonSerializer.Deserialize(c.Reminder, LocalJsonContext.Default.Reminder),
            c.Cv is null ? null : JsonSerializer.Deserialize(c.Cv, LocalJsonContext.Default.OfferCv)))];
    }

    public async Task CompleteAsync(Guid id, CancellationToken cancellationToken)
    {
        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        await db.PendingChanges.Where(c => c.Id == id).ExecuteDeleteAsync(cancellationToken);
    }

    public async Task DiscardForOfferAsync(Guid offerId, CancellationToken cancellationToken)
    {
        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        await db.PendingChanges.Where(c => c.OfferId == offerId).ExecuteDeleteAsync(cancellationToken);
    }

    public async Task ClearAsync(CancellationToken cancellationToken)
    {
        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        await db.PendingChanges.ExecuteDeleteAsync(cancellationToken);
    }
}
