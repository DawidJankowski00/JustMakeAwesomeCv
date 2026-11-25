using System.Data.Common;
using System.Globalization;
using Jmac.Infrastructure.Persistence.Interceptors;
using Jmac.SharedKernel.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Query;
using Microsoft.EntityFrameworkCore.Storage;

namespace Jmac.Infrastructure.Persistence;

/// <summary>
/// The shared row version counter (see <see cref="RowVersionInterceptor"/>). Bulk statements bypass the
/// interceptor, so a row changed by <c>ExecuteUpdate</c> gets its new version here, in the same transaction.
/// </summary>
public static class RowVersions
{
    /// <summary>
    /// Raises the counter by <paramref name="count"/> inside the current transaction and returns the first of the
    /// new versions. The transaction holds SQLite's write lock from its first statement, so versions are unique and
    /// only grow; the committed counter value is the newest committed version.
    /// </summary>
    public static async Task<ulong> ReserveAsync(DatabaseFacade database, int count, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(database);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(count);
        var transaction = database.CurrentTransaction
            ?? throw new InvalidOperationException("Row versions are reserved only inside the transaction that writes the rows.");

        await using DbCommand command = database.GetDbConnection().CreateCommand();
        command.Transaction = transaction.GetDbTransaction();
        command.CommandText = string.Create(
            CultureInfo.InvariantCulture,
            $"UPDATE \"{RowVersionInterceptor.CounterTable}\" SET \"Value\" = \"Value\" + {count} WHERE \"Id\" = 1 RETURNING \"Value\";");
        var last = Convert.ToInt64(await command.ExecuteScalarAsync(cancellationToken), CultureInfo.InvariantCulture);
        return (ulong)(last - count + 1);
    }

    /// <summary>
    /// <c>ExecuteUpdate</c> for at most one row that also gives the row a new <see cref="Entity.RowVersion"/>, so its
    /// ETag changes and a stale <c>If-Match</c> fails. Runs in the caller's transaction or its own. Several rows
    /// need distinct versions (the sync feed pages by version): load and save them instead.
    /// </summary>
    /// <returns>The number of rows changed (0 or 1).</returns>
    public static async Task<int> ExecuteUpdateWithNewVersionAsync<T>(
        this IQueryable<T> row,
        DbContext context,
        Action<UpdateSettersBuilder<T>> setters,
        CancellationToken cancellationToken)
        where T : Entity
    {
        ArgumentNullException.ThrowIfNull(row);
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(setters);

        var owned = context.Database.CurrentTransaction is null
            ? await context.Database.BeginTransactionAsync(cancellationToken)
            : null;
        try
        {
            var matches = await row.Take(2).CountAsync(cancellationToken);
            if (matches > 1)
            {
                throw new InvalidOperationException("ExecuteUpdateWithNewVersionAsync changes one row; load and save several rows instead.");
            }

            var changed = 0;
            if (matches == 1)
            {
                var version = await ReserveAsync(context.Database, 1, cancellationToken);
                changed = await row.ExecuteUpdateAsync(
                    set =>
                    {
                        setters(set);
                        set.SetProperty(entity => entity.RowVersion, version);
                    },
                    cancellationToken);
            }

            if (owned is not null)
            {
                await owned.CommitAsync(cancellationToken);
            }

            return changed;
        }
        finally
        {
            if (owned is not null)
            {
                await owned.DisposeAsync();
            }
        }
    }
}
