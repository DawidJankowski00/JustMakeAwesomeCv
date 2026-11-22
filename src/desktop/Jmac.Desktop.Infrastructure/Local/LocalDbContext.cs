using Jmac.Desktop.Core.Settings;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace Jmac.Desktop.Infrastructure.Local;

/// <summary>A small value stored on this computer (preferences, later the sync position).</summary>
public sealed class LocalSetting
{
    public required string Key { get; set; }

    public required string Value { get; set; }
}

/// <summary>
/// The app's SQLite database on this computer: preferences now, the offer cache and the change queue in the
/// next milestones. The schema changes only through migrations, applied at start-up.
/// </summary>
public sealed class LocalDbContext(DbContextOptions<LocalDbContext> options) : DbContext(options)
{
    public DbSet<LocalSetting> Settings => Set<LocalSetting>();

    public DbSet<LocalStage> Stages => Set<LocalStage>();

    public DbSet<LocalOffer> Offers => Set<LocalOffer>();

    public DbSet<LocalPendingChange> PendingChanges => Set<LocalPendingChange>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<LocalStage>(stage =>
        {
            stage.ToTable("Stages");
            stage.HasKey(s => s.Id);
            stage.Property(s => s.Id).HasConversion<string>().HasMaxLength(40);
            stage.Property(s => s.LabelPl).HasMaxLength(100);
            stage.Property(s => s.LabelEn).HasMaxLength(100);
            stage.Property(s => s.Color).HasMaxLength(20);
        });

        modelBuilder.Entity<LocalOffer>(offer =>
        {
            // Enums as their names, like the API's JSON (readable). A value added to the API needs a new app
            // version: an unknown name fails here as it fails when the API's JSON is read.
            offer.ToTable("Offers");
            offer.HasKey(o => o.Id);
            offer.Property(o => o.Title).HasMaxLength(300);
            offer.Property(o => o.Company).HasMaxLength(200);
            offer.Property(o => o.WorkMode).HasConversion<string>().HasMaxLength(20);
            offer.Property(o => o.Source).HasConversion<string>().HasMaxLength(20);
            offer.Property(o => o.Stage).HasConversion<string>().HasMaxLength(40);
            offer.Property(o => o.SalaryPeriod).HasConversion<string>().HasMaxLength(10);
            offer.Property(o => o.ETag).HasMaxLength(40);
        });

        modelBuilder.Entity<LocalPendingChange>(change =>
        {
            change.ToTable("PendingChanges");
            change.HasKey(c => c.Sequence);
            change.Property(c => c.Sequence).ValueGeneratedOnAdd();
            change.HasIndex(c => c.Id).IsUnique();
            change.HasIndex(c => c.OfferId);
            change.Property(c => c.Kind).HasConversion<string>().HasMaxLength(20);
            change.Property(c => c.Stage).HasConversion<string>().HasMaxLength(40);
        });

        modelBuilder.Entity<LocalSetting>(setting =>
        {
            setting.ToTable("Settings");
            setting.HasKey(s => s.Key);
            setting.Property(s => s.Key).HasMaxLength(100);
            setting.Property(s => s.Value).HasMaxLength(4000);
        });
    }
}

/// <summary>Stores preferences in the local database.</summary>
internal sealed class SqliteSettingsStore(IDbContextFactory<LocalDbContext> contexts) : ISettingsStore
{
    public async Task<string?> GetAsync(string key, CancellationToken cancellationToken)
    {
        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        return await db.Settings.AsNoTracking().Where(s => s.Key == key).Select(s => s.Value).FirstOrDefaultAsync(cancellationToken);
    }

    public async Task SetAsync(string key, string? value, CancellationToken cancellationToken)
    {
        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        var setting = await db.Settings.FirstOrDefaultAsync(s => s.Key == key, cancellationToken);
        if (value is null)
        {
            if (setting is not null)
            {
                db.Settings.Remove(setting);
            }
        }
        else if (setting is null)
        {
            db.Settings.Add(new LocalSetting { Key = key, Value = value });
        }
        else
        {
            setting.Value = value;
        }

        await db.SaveChangesAsync(cancellationToken);
    }
}

/// <summary>For <c>dotnet ef migrations add</c> (a throwaway file path; the app passes its own).</summary>
internal sealed class LocalDbContextDesignFactory : IDesignTimeDbContextFactory<LocalDbContext>
{
    public LocalDbContext CreateDbContext(string[] args) =>
        new(new DbContextOptionsBuilder<LocalDbContext>().UseSqlite("Data Source=design.db").Options);
}
