using Jmac.Infrastructure.Persistence;
using Jmac.Modules.Ai.Domain;
using Jmac.SharedKernel.Users;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace Jmac.Modules.Ai.Persistence;

public sealed class AiDbContext(DbContextOptions<AiDbContext> options, ICurrentUser currentUser)
    : ModuleDbContext(options, currentUser)
{
    public const string SchemaName = "ai";

    public override string Schema => SchemaName;

    public DbSet<AiExtraction> Extractions => Set<AiExtraction>();

    public DbSet<AiTailoring> Tailorings => Set<AiTailoring>();

    public DbSet<AiUsageDaily> UsageDaily => Set<AiUsageDaily>();

    public DbSet<AiModelUsageDaily> ModelUsageDaily => Set<AiModelUsageDaily>();

    /// <summary>
    /// Counts one request of the current user (atomic: parallel requests never lose an increment).
    /// Row-level security limits the statement to the user's own rows.
    /// </summary>
    public Task AddUserUsageAsync(
        Guid userId, DateOnly day, string feature, int? inputTokens, int? outputTokens, CancellationToken cancellationToken) =>
        Database.ExecuteSqlInterpolatedAsync(
            $"""
            MERGE [ai].[UsageDaily] WITH (HOLDLOCK) AS target
            USING (SELECT {userId} AS UserId, {day} AS [Day], {feature} AS Feature) AS source
                ON target.UserId = source.UserId AND target.[Day] = source.[Day] AND target.Feature = source.Feature
            WHEN MATCHED THEN UPDATE SET
                Requests = target.Requests + 1,
                InputTokens = target.InputTokens + {inputTokens ?? 0},
                OutputTokens = target.OutputTokens + {outputTokens ?? 0}
            WHEN NOT MATCHED THEN INSERT (UserId, [Day], Feature, Requests, InputTokens, OutputTokens)
                VALUES (source.UserId, source.[Day], source.Feature, 1, {inputTokens ?? 0}, {outputTokens ?? 0});
            """,
            cancellationToken);

    /// <summary>
    /// Counts one request sent to a model and returns the day's total, so the caller can tell whether it
    /// went over the provider's daily limit. With <paramref name="exhausted"/> the day is marked as used
    /// up (the provider said so) without counting a request.
    /// </summary>
    public async Task<int> AddModelRequestAsync(
        DateOnly day, string provider, string model, bool exhausted, CancellationToken cancellationToken)
    {
        var increment = exhausted ? 0 : 1;
        var totals = await Database.SqlQuery<int>(
            $"""
            MERGE [ai].[ModelUsageDaily] WITH (HOLDLOCK) AS target
            USING (SELECT {day} AS [Day], {provider} AS Provider, {model} AS Model) AS source
                ON target.[Day] = source.[Day] AND target.Provider = source.Provider AND target.Model = source.Model
            WHEN MATCHED THEN UPDATE SET
                Requests = target.Requests + {increment},
                Exhausted = CASE WHEN {exhausted} = 1 THEN 1 ELSE target.Exhausted END
            WHEN NOT MATCHED THEN INSERT ([Day], Provider, Model, Requests, Exhausted)
                VALUES (source.[Day], source.Provider, source.Model, {increment}, {exhausted})
            OUTPUT inserted.Requests AS [Value];
            """).ToListAsync(cancellationToken);
        return totals.Single();
    }

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        ArgumentNullException.ThrowIfNull(modelBuilder);

        modelBuilder.Entity<AiExtraction>(extraction =>
        {
            extraction.ToTable("Extractions");
            extraction.Property(e => e.InputHash).HasMaxLength(64).IsUnicode(false);
            extraction.Property(e => e.Provider).HasMaxLength(40);
            extraction.Property(e => e.Model).HasMaxLength(100);
            extraction.Property(e => e.PromptVersion).HasMaxLength(40);
            extraction.Property(e => e.Output).HasColumnType("nvarchar(max)");
            extraction.HasIndex(e => new { e.UserId, e.InputHash, e.PromptVersion, e.Provider, e.Model });
        });

        modelBuilder.Entity<AiTailoring>(tailoring =>
        {
            tailoring.ToTable("Tailorings");
            tailoring.Property(t => t.InputHash).HasMaxLength(64).IsUnicode(false);
            tailoring.Property(t => t.Provider).HasMaxLength(40);
            tailoring.Property(t => t.Model).HasMaxLength(100);
            tailoring.Property(t => t.PromptVersion).HasMaxLength(40);
            tailoring.Property(t => t.Selection).HasColumnType("nvarchar(max)");
            tailoring.HasIndex(t => new { t.UserId, t.OfferId, t.InputHash, t.PromptVersion, t.Provider, t.Model });
        });

        modelBuilder.Entity<AiUsageDaily>(usage =>
        {
            usage.ToTable("UsageDaily");
            usage.HasKey(u => new { u.UserId, u.Day, u.Feature });
            usage.Property(u => u.Feature).HasMaxLength(40);
            // Read-only in the model: the counters are changed only by the MERGE statements above.
            usage.Property(u => u.Requests);
            usage.Property(u => u.InputTokens);
            usage.Property(u => u.OutputTokens);
        });

        modelBuilder.Entity<AiModelUsageDaily>(usage =>
        {
            usage.ToTable("ModelUsageDaily");
            usage.HasKey(u => new { u.Day, u.Provider, u.Model });
            usage.Property(u => u.Provider).HasMaxLength(40);
            usage.Property(u => u.Model).HasMaxLength(100);
            usage.Property(u => u.Requests);
            usage.Property(u => u.Exhausted);
        });

        base.OnModelCreating(modelBuilder);
    }
}

/// <summary>Used by <c>dotnet ef</c> to create migrations without starting the API.</summary>
public sealed class AiDbContextFactory : IDesignTimeDbContextFactory<AiDbContext>
{
    public AiDbContext CreateDbContext(string[] args) =>
        new(DesignTime.Options<AiDbContext>(AiDbContext.SchemaName), DesignTime.User);
}
