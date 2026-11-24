using Jmac.Infrastructure.Persistence;
using Jmac.Modules.Sync.Domain;
using Jmac.SharedKernel.Users;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace Jmac.Modules.Sync.Persistence;

public sealed class SyncDbContext(DbContextOptions<SyncDbContext> options, ICurrentUser currentUser)
    : ModuleDbContext(options, currentUser)
{
    public const string SchemaName = "sync";

    public override string Schema => SchemaName;

    public DbSet<IdempotencyRecord> IdempotencyKeys => Set<IdempotencyRecord>();

    /// <summary>
    /// Highest committed row version: the counter is raised in the same transaction as the rows it stamps and readers
    /// see committed data only, so every row with a lower or equal version is committed and a client that stores this
    /// value as its sync token never skips rows of a save still in flight.
    /// </summary>
    public async Task<ulong> GetCommittedRowVersionAsync(CancellationToken cancellationToken)
    {
        var committed = await Database.SqlQueryRaw<long>(
                $"SELECT \"Value\" FROM \"{Jmac.Infrastructure.Persistence.Interceptors.RowVersionInterceptor.CounterTable}\" WHERE \"Id\" = 1")
            .SingleAsync(cancellationToken);
        return (ulong)committed;
    }

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        ArgumentNullException.ThrowIfNull(modelBuilder);

        modelBuilder.Entity<IdempotencyRecord>(record =>
        {
            record.ToTable("IdempotencyKeys");
            record.Property(r => r.Key).HasMaxLength(100);
            record.Property(r => r.RequestHash).HasMaxLength(64).IsUnicode(false);
            record.Property(r => r.Location).HasMaxLength(500);
            record.Property(r => r.ETag).HasMaxLength(40).IsUnicode(false);
            record.HasIndex(r => new { r.UserId, r.Key }).IsUnique();
            record.HasIndex(r => new { r.UserId, r.CreatedAt });
        });

        base.OnModelCreating(modelBuilder);
    }
}

/// <summary>Used by <c>dotnet ef</c> to create migrations without starting the API.</summary>
public sealed class SyncDbContextFactory : IDesignTimeDbContextFactory<SyncDbContext>
{
    public SyncDbContext CreateDbContext(string[] args) =>
        new(DesignTime.Options<SyncDbContext>(SyncDbContext.SchemaName), DesignTime.User);
}
