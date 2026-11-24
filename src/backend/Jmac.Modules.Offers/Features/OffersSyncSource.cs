using Jmac.Modules.Offers.Domain;
using Jmac.Modules.Offers.Persistence;
using Jmac.SharedKernel.Contracts;
using Microsoft.EntityFrameworkCore;

namespace Jmac.Modules.Offers.Features;

/// <summary>Offers, stage history, folders and files for offline clients (tombstones included).</summary>
internal sealed class OffersSyncSource(OffersDbContext db) : ISyncSource
{
    public const string OfferEntity = "offer";
    public const string StageHistoryEntity = "offerStageHistory";
    public const string FolderEntity = "offerFolder";
    public const string FileEntity = "offerFile";
    public const string ReminderEntity = "offerReminder";

    public async Task<IReadOnlyList<SyncChange>> GetChangesAsync(
        Guid userId, ulong since, ulong upTo, int limit, CancellationToken cancellationToken)
    {
        // Query filters hide deleted rows, so they are bypassed here and the user filter is applied explicitly.
        var offers = await db.Offers.IgnoreQueryFilters().AsNoTracking()
            .Where(o => o.UserId == userId && o.RowVersion > since && o.RowVersion <= upTo)
            .OrderBy(o => o.RowVersion).Take(limit).ToListAsync(cancellationToken);

        var history = await db.StageHistory.IgnoreQueryFilters().AsNoTracking()
            .Where(h => h.UserId == userId && h.RowVersion > since && h.RowVersion <= upTo)
            .OrderBy(h => h.RowVersion).Take(limit).ToListAsync(cancellationToken);

        var folders = await db.Folders.IgnoreQueryFilters().AsNoTracking()
            .Where(f => f.UserId == userId && f.RowVersion > since && f.RowVersion <= upTo)
            .OrderBy(f => f.RowVersion).Take(limit).ToListAsync(cancellationToken);

        var files = await db.Files.IgnoreQueryFilters().AsNoTracking()
            .Where(f => f.UserId == userId && f.RowVersion > since && f.RowVersion <= upTo)
            .Where(f => f.Status == FileStatus.Available || f.DeletedAt != null)
            .OrderBy(f => f.RowVersion).Take(limit).ToListAsync(cancellationToken);

        var reminders = await db.Reminders.IgnoreQueryFilters().AsNoTracking()
            .Where(r => r.UserId == userId && r.RowVersion > since && r.RowVersion <= upTo)
            .OrderBy(r => r.RowVersion).Take(limit).ToListAsync(cancellationToken);

        return
        [
            .. offers.Select(o => new SyncChange(OfferEntity, o.Id, o.RowVersion, o.DeletedAt is not null,
                o.DeletedAt is null ? o.ToDetails([]) : null)),
            .. history.Select(h => new SyncChange(StageHistoryEntity, h.Id, h.RowVersion, false,
                new { h.OfferId, Entry = new TimelineEntry(h.Id, h.FromStageId, h.ToStageId, h.ChangedAt, h.Note, h.Source) })),
            .. folders.Select(f => new SyncChange(FolderEntity, f.Id, f.RowVersion, f.DeletedAt is not null,
                f.DeletedAt is null ? new { f.OfferId, Folder = new FolderResponse(f.Id, f.ParentId, f.Name, f.Kind, f.SortOrder) } : null)),
            .. files.Select(f => new SyncChange(FileEntity, f.Id, f.RowVersion, f.DeletedAt is not null,
                f.DeletedAt is null ? FileEndpoints.ToResponse(f) : null)),
            .. reminders.Select(r => new SyncChange(ReminderEntity, r.Id, r.RowVersion, r.DeletedAt is not null,
                r.DeletedAt is null ? ReminderEndpoints.ToResponse(r) : null)),
        ];
    }
}
