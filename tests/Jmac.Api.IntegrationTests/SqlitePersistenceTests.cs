using Jmac.Api.IntegrationTests.Infrastructure;
using Jmac.Infrastructure.Persistence;
using Jmac.SharedKernel.Domain;
using Jmac.SharedKernel.Users;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Storage;

namespace Jmac.Api.IntegrationTests;

/// <summary>The SQLite conventions shared by every module context, on real database files.</summary>
public sealed class SqlitePersistenceTests(ApiFactory factory) : IDisposable
{
    private static readonly string[] Modules = ["users", "offers", "profile", "cv", "sync", "ai"];

    private readonly string _folder = Directory.CreateTempSubdirectory("jmac-sqlite-").FullName;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Every_module_has_its_own_history_table_with_its_baseline()
    {
        await using var connection = new SqliteConnection(factory.DatabaseConnectionString);
        await connection.OpenAsync(Ct);

        foreach (var module in Modules)
        {
            var history = DatabaseInitializer.HistoryTable(module);
            var migrations = await QueryAsync(connection, $"SELECT \"MigrationId\" FROM \"{history}\"");
            Assert.Contains(migrations, id => id.EndsWith("_LocalBaseline", StringComparison.Ordinal));
        }
    }

    [Fact]
    public async Task Every_table_carries_the_prefix_of_its_module()
    {
        await using var connection = new SqliteConnection(factory.DatabaseConnectionString);
        await connection.OpenAsync(Ct);

        var tables = await QueryAsync(connection, "SELECT \"name\" FROM sqlite_master WHERE \"type\" = 'table' AND \"name\" NOT LIKE 'sqlite_%'");

        // EF Core's migration lock is one table for the whole file, which serializes the modules' migrations.
        Assert.Contains("offers_Offers", tables);
        Assert.All(tables.Where(table => table != "__EFMigrationsLock"), table => Assert.True(
            Modules.Any(module => table.StartsWith(module + "_", StringComparison.Ordinal) || table == DatabaseInitializer.HistoryTable(module)),
            $"Table '{table}' has no module prefix."));
    }

    [Fact]
    public async Task Two_modules_with_the_same_table_name_keep_their_rows_apart()
    {
        await using var alpha = CreateContext<AlphaContext>();
        await using var beta = CreateContext<BetaContext>();
        await alpha.GetService<IRelationalDatabaseCreator>().CreateAsync(Ct);
        await alpha.GetService<IRelationalDatabaseCreator>().CreateTablesAsync(Ct);
        await beta.GetService<IRelationalDatabaseCreator>().CreateTablesAsync(Ct);

        alpha.Items.Add(new ProbeItem(Guid.CreateVersion7(), DateTimeOffset.UtcNow));
        await alpha.SaveChangesAsync(Ct);

        Assert.Equal("alpha_Items", alpha.Model.FindEntityType(typeof(ProbeItem))!.GetTableName());
        Assert.Equal("beta_Items", beta.Model.FindEntityType(typeof(ProbeItem))!.GetTableName());
        Assert.Single(await alpha.Items.ToListAsync(Ct));
        Assert.Empty(await beta.Items.ToListAsync(Ct));
    }

    [Fact]
    public async Task Timestamps_are_ordered_and_compared_in_SQL_with_millisecond_precision()
    {
        await using var context = CreateContext<AlphaContext>();
        await context.Database.EnsureCreatedAsync(Ct);
        var start = new DateTimeOffset(2026, 3, 1, 10, 0, 0, 123, TimeSpan.FromHours(2));
        var items = Enumerable.Range(0, 4).Select(i => new ProbeItem(Guid.CreateVersion7(), start.AddMilliseconds(i))).ToList();
        context.Items.AddRange(items);
        await context.SaveChangesAsync(Ct);
        context.ChangeTracker.Clear();

        var query = context.Items
            .Where(item => item.At > start && item.At <= start.AddMilliseconds(2))
            .OrderByDescending(item => item.At);
        var found = await query.ToListAsync(Ct);

        var sql = query.ToQueryString();
        Assert.Contains("WHERE", sql, StringComparison.Ordinal);
        Assert.Contains("ORDER BY \"a\".\"At\" DESC", sql, StringComparison.Ordinal);
        Assert.Equal([items[2].Id, items[1].Id], found.Select(item => item.Id));
        Assert.Equal(items[1].At, found[1].At);
        Assert.Equal(TimeSpan.Zero, found[1].At.Offset);
    }

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        Directory.Delete(_folder, recursive: true);
    }

    private TContext CreateContext<TContext>()
        where TContext : DbContext
    {
        var options = new DbContextOptionsBuilder<TContext>()
            .UseSqlite($"Data Source={Path.Combine(_folder, "probe.db")}")
            .Options;
        return (TContext)Activator.CreateInstance(typeof(TContext), options)!;
    }

    private static async Task<List<string>> QueryAsync(SqliteConnection connection, string sql)
    {
        await using var command = connection.CreateCommand();
#pragma warning disable CA2100 // Test-only statements built from constants.
        command.CommandText = sql;
#pragma warning restore CA2100
        var values = new List<string>();
        await using var reader = await command.ExecuteReaderAsync(Ct);
        while (await reader.ReadAsync(Ct))
        {
            values.Add(reader.GetString(0));
        }

        return values;
    }

    private sealed class Anonymous : ICurrentUser
    {
        public Guid? UserId => null;
    }

    public sealed class ProbeItem(Guid id, DateTimeOffset at) : Entity(id)
    {
        public DateTimeOffset At { get; private set; } = at;
    }

    private sealed class AlphaContext(DbContextOptions<AlphaContext> options) : ModuleDbContext(options, new Anonymous())
    {
        public override string Schema => "alpha";

        public DbSet<ProbeItem> Items => Set<ProbeItem>();
    }

    private sealed class BetaContext(DbContextOptions<BetaContext> options) : ModuleDbContext(options, new Anonymous())
    {
        public override string Schema => "beta";

        public DbSet<ProbeItem> Items => Set<ProbeItem>();
    }
}
