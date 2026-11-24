using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Microsoft.EntityFrameworkCore.Metadata.Conventions;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;

namespace Jmac.Infrastructure.Persistence;

/// <summary>
/// Timestamps as UTC Unix milliseconds: SQLite stores <see cref="DateTimeOffset"/> as text, which it can neither
/// order nor compare in SQL; a number keeps ordering, ranges and indexes in the database (precision: 1 ms, like the
/// former <c>datetimeoffset(3)</c>).
/// </summary>
public sealed class UnixMillisecondsConverter() : ValueConverter<DateTimeOffset, long>(
    value => value.ToUnixTimeMilliseconds(),
    value => DateTimeOffset.FromUnixTimeMilliseconds(value));

/// <summary>
/// SQLite has no schemas: every table of a module gets the module's name as a prefix (<c>offers_Offers</c>), so the
/// modules share one database file without name clashes.
/// </summary>
public sealed class TablePrefixConvention(string prefix) : IModelFinalizingConvention
{
    public void ProcessModelFinalizing(IConventionModelBuilder modelBuilder, IConventionContext<IConventionModelBuilder> context)
    {
        ArgumentNullException.ThrowIfNull(modelBuilder);

        // Names first, then the changes: owned types that share their owner's table keep sharing it.
        var tables = modelBuilder.Metadata.GetEntityTypes()
            .Select(type => (Type: type, Table: type.GetTableName()))
            .Where(item => item.Table is not null)
            .Select(item => (item.Type, Table: item.Table!))
            .ToList();
        foreach (var (type, table) in tables)
        {
            if (!table.StartsWith(prefix + "_", StringComparison.Ordinal))
            {
                type.SetTableName($"{prefix}_{table}");
            }

            type.SetSchema(null);
        }
    }
}

/// <summary>Model settings of the row version used as the optimistic concurrency token and the sync position.</summary>
internal static class RowVersionModel
{
    /// <summary>The value comes from <see cref="Interceptors.RowVersionInterceptor"/>, never from the database.</summary>
    public static void Configure(EntityTypeBuilder builder) =>
        builder.Property(nameof(SharedKernel.Domain.Entity.RowVersion))
            .IsConcurrencyToken()
            .ValueGeneratedNever()
            .HasConversion<long>();
}
