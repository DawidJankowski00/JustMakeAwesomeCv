using System.Linq.Expressions;
using Jmac.SharedKernel.Domain;
using Jmac.SharedKernel.Users;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;

namespace Jmac.Infrastructure.Persistence;

/// <summary>
/// Base for the per-module database contexts. Each module owns its tables (prefixed with the module name, since SQLite
/// has no schemas) and its own migrations.
/// Shared conventions applied here:
/// <list type="bullet">
/// <item>user-owned entities are filtered by the current user (the only guard: SQLite has no row-level security),</item>
/// <item>soft-deleted entities are hidden by default,</item>
/// <item><see cref="Entity.RowVersion"/> is a concurrency token stamped from one counter (see <c>RowVersionInterceptor</c>),</item>
/// <item>timestamps are UTC Unix milliseconds, decimals are stored as doubles (SQLite can order and compare both).</item>
/// </list>
/// </summary>
public abstract class ModuleDbContext(DbContextOptions options, ICurrentUser currentUser) : DbContext(options)
{
    /// <summary>The module's name, the prefix of its tables, e.g. <c>offers</c>.</summary>
    public abstract string Schema { get; }

    /// <summary>Current user ID used by the global query filters (evaluated per query).</summary>
    protected Guid? CurrentUserId => currentUser.UserId;

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        ArgumentNullException.ThrowIfNull(modelBuilder);
        SqlSearch.Map(modelBuilder);

        foreach (var entityType in modelBuilder.Model.GetEntityTypes().Where(type => type.BaseType is null))
        {
            ApplyEntityConventions(modelBuilder, entityType);
        }
    }

    protected override void ConfigureConventions(ModelConfigurationBuilder configurationBuilder)
    {
        ArgumentNullException.ThrowIfNull(configurationBuilder);
        configurationBuilder.Properties<DateTimeOffset>().HaveConversion<UnixMillisecondsConverter>();
        configurationBuilder.Properties<decimal>().HaveConversion<double>();
        configurationBuilder.Properties<string>().HaveMaxLength(400);
        configurationBuilder.Conventions.Add(_ => new TablePrefixConvention(Schema));
    }

    private void ApplyEntityConventions(ModelBuilder modelBuilder, IMutableEntityType entityType)
    {
        var clrType = entityType.ClrType;
        var builder = modelBuilder.Entity(clrType);

        if (typeof(Entity).IsAssignableFrom(clrType))
        {
            builder.Property(nameof(Entity.Id)).ValueGeneratedNever();
            builder.Property(nameof(Entity.CreatedAt));
            builder.Property(nameof(Entity.UpdatedAt));
            RowVersionModel.Configure(builder);
        }

        if (typeof(IUserOwned).IsAssignableFrom(clrType))
        {
            builder.HasIndex(nameof(IUserOwned.UserId));
        }

        var filter = BuildFilter(clrType);
        if (filter is not null)
        {
            builder.HasQueryFilter(filter);
        }
    }

    private LambdaExpression? BuildFilter(Type clrType)
    {
        var parameter = Expression.Parameter(clrType, "e");
        Expression? body = null;

        if (typeof(IUserOwned).IsAssignableFrom(clrType))
        {
            // e.UserId == this.CurrentUserId — EF Core parameterizes the context member per query.
            var userId = Expression.Convert(Expression.Property(parameter, nameof(IUserOwned.UserId)), typeof(Guid?));
            var current = Expression.Property(Expression.Constant(this), nameof(CurrentUserId));
            body = Expression.Equal(userId, current);
        }

        if (typeof(ISoftDeletable).IsAssignableFrom(clrType))
        {
            var notDeleted = Expression.Equal(
                Expression.Property(parameter, nameof(ISoftDeletable.DeletedAt)),
                Expression.Constant(null, typeof(DateTimeOffset?)));
            body = body is null ? notDeleted : Expression.AndAlso(body, notDeleted);
        }

        return body is null ? null : Expression.Lambda(body, parameter);
    }
}
