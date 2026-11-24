using Jmac.Desktop.Core.Offers;
using Microsoft.EntityFrameworkCore;

namespace Jmac.Desktop.Infrastructure.Local;

/// <summary>A reminder of an offer (the <c>Reminders</c> table).</summary>
public sealed class LocalReminder
{
    public Guid Id { get; set; }

    public Guid OfferId { get; set; }

    public DateTimeOffset DueAt { get; set; }

    public required string Text { get; set; }

    public DateTimeOffset? DoneAt { get; set; }

    public Reminder ToReminder() => new(Id, OfferId, DueAt, Text, DoneAt);
}

/// <summary>The reminders in the local database, next to the offers they belong to.</summary>
internal sealed class ReminderStore(IDbContextFactory<LocalDbContext> contexts) : IReminderStore
{
    public async Task<IReadOnlyList<Reminder>> GetForOfferAsync(Guid offerId, CancellationToken cancellationToken)
    {
        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        var rows = await db.Reminders.AsNoTracking().Where(r => r.OfferId == offerId).ToListAsync(cancellationToken);
        return [.. rows.OrderBy(r => r.DueAt).Select(r => r.ToReminder())];
    }

    public async Task<IReadOnlyList<Reminder>> GetOpenAsync(CancellationToken cancellationToken)
    {
        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        var rows = await db.Reminders.AsNoTracking().Where(r => r.DoneAt == null).ToListAsync(cancellationToken);
        return [.. rows.OrderBy(r => r.DueAt).Select(r => r.ToReminder())];
    }

    public async Task<Reminder?> GetAsync(Guid id, CancellationToken cancellationToken)
    {
        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        return (await db.Reminders.AsNoTracking().FirstOrDefaultAsync(r => r.Id == id, cancellationToken))?.ToReminder();
    }

    public async Task SaveAsync(Reminder reminder, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(reminder);
        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        var row = await db.Reminders.FirstOrDefaultAsync(r => r.Id == reminder.Id, cancellationToken);
        if (row is null)
        {
            db.Reminders.Add(new LocalReminder { Id = reminder.Id, OfferId = reminder.OfferId, DueAt = reminder.DueAt, Text = reminder.Text, DoneAt = reminder.DoneAt });
        }
        else
        {
            row.OfferId = reminder.OfferId;
            row.DueAt = reminder.DueAt;
            row.Text = reminder.Text;
            row.DoneAt = reminder.DoneAt;
        }

        await db.SaveChangesAsync(cancellationToken);
    }

    public async Task RemoveAsync(Guid id, CancellationToken cancellationToken)
    {
        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        await db.Reminders.Where(r => r.Id == id).ExecuteDeleteAsync(cancellationToken);
    }

    public async Task RemoveForOfferAsync(Guid offerId, CancellationToken cancellationToken)
    {
        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        await db.Reminders.Where(r => r.OfferId == offerId).ExecuteDeleteAsync(cancellationToken);
    }

    public async Task ClearAsync(CancellationToken cancellationToken)
    {
        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        await db.Reminders.ExecuteDeleteAsync(cancellationToken);
    }
}
