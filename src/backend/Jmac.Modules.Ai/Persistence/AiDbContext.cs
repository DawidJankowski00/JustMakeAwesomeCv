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

    public DbSet<AiTailoringDraft> TailoringDrafts => Set<AiTailoringDraft>();

    public DbSet<AiUsageDaily> UsageDaily => Set<AiUsageDaily>();

    public DbSet<AiModelUsageDaily> ModelUsageDaily => Set<AiModelUsageDaily>();

    /// <summary>
    /// Counts one request of the current user (atomic: parallel requests never lose an increment).
    /// </summary>
    public Task AddUserUsageAsync(
        Guid userId, DateOnly day, string feature, int? inputTokens, int? outputTokens, CancellationToken cancellationToken) =>
        // Guids are stored as upper-case text by the SQLite provider; the parameter must match that form.
        Database.ExecuteSqlInterpolatedAsync(
            $"""
            INSERT INTO "ai_UsageDaily" ("UserId", "Day", "Feature", "Requests", "InputTokens", "OutputTokens")
            VALUES ({userId.ToString().ToUpperInvariant()}, {day}, {feature}, 1, {inputTokens ?? 0}, {outputTokens ?? 0})
            ON CONFLICT ("UserId", "Day", "Feature") DO UPDATE SET
                "Requests" = "Requests" + 1,
                "InputTokens" = "InputTokens" + excluded."InputTokens",
                "OutputTokens" = "OutputTokens" + excluded."OutputTokens";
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
            INSERT INTO "ai_ModelUsageDaily" ("Day", "Provider", "Model", "Requests", "Exhausted")
            VALUES ({day}, {provider}, {model}, {increment}, {exhausted})
            ON CONFLICT ("Day", "Provider", "Model") DO UPDATE SET
                "Requests" = "Requests" + {increment},
                "Exhausted" = CASE WHEN {exhausted} = 1 THEN 1 ELSE "Exhausted" END
            RETURNING "Requests" AS "Value";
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
            extraction.HasIndex(e => new { e.UserId, e.InputHash, e.PromptVersion, e.Provider, e.Model });
        });

        modelBuilder.Entity<AiTailoring>(tailoring =>
        {
            tailoring.ToTable("Tailorings");
            tailoring.Property(t => t.InputHash).HasMaxLength(64).IsUnicode(false);
            tailoring.Property(t => t.Provider).HasMaxLength(40);
            tailoring.Property(t => t.Model).HasMaxLength(100);
            tailoring.Property(t => t.PromptVersion).HasMaxLength(40);
            tailoring.HasIndex(t => new { t.UserId, t.OfferId, t.InputHash, t.PromptVersion, t.Provider, t.Model });
        });

        modelBuilder.Entity<AiTailoringDraft>(draft =>
        {
            draft.ToTable("TailoringDrafts");
            draft.Property(d => d.Language).HasMaxLength(2).IsUnicode(false);
            draft.Property(d => d.Source).HasMaxLength(40);
            draft.HasIndex(d => new { d.UserId, d.OfferId });
        });

        modelBuilder.Entity<AiUsageDaily>(usage =>
        {
            usage.ToTable("UsageDaily");
            usage.HasKey(u => new { u.UserId, u.Day, u.Feature });
            usage.Property(u => u.Feature).HasMaxLength(40);
            // Read-only in the model: the counters are changed only by the upserts above.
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
