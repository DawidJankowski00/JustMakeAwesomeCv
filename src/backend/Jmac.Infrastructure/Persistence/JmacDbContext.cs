using Microsoft.EntityFrameworkCore;

namespace Jmac.Infrastructure.Persistence;

/// <summary>
/// Application database context. Module entities, configurations and migrations are added as the
/// modules are implemented.
/// </summary>
public sealed class JmacDbContext(DbContextOptions<JmacDbContext> options) : DbContext(options)
{
    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        ArgumentNullException.ThrowIfNull(modelBuilder);
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(JmacDbContext).Assembly);
    }
}
