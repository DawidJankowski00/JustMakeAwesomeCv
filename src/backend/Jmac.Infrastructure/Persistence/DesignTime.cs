using Jmac.SharedKernel.Users;
using Microsoft.EntityFrameworkCore;

namespace Jmac.Infrastructure.Persistence;

/// <summary>Helpers for <c>IDesignTimeDbContextFactory</c> implementations used by <c>dotnet ef</c>.</summary>
public static class DesignTime
{
    public static ICurrentUser User { get; } = new AnonymousUser();

    public static DbContextOptions<TContext> Options<TContext>(string schema)
        where TContext : DbContext =>
        new DbContextOptionsBuilder<TContext>()
            .UseSqlite("Data Source=jmac-design-time.db", sqlite => sqlite.MigrationsHistoryTable(DatabaseInitializer.HistoryTable(schema)))
            .Options;

    private sealed class AnonymousUser : ICurrentUser
    {
        public Guid? UserId => null;
    }
}
