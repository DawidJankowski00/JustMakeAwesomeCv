using System.Linq.Expressions;
using Jmac.SharedKernel.Domain;
using Jmac.SharedKernel.Users;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;

namespace Jmac.Infrastructure.Persistence;

/// <summary>
/// Base for the per-module database contexts. Each module owns one SQL schema and its own migrations.
/// Shared conventions applied here:
/// <list type="bullet">
/// <item>user-owned entities are filtered by the current user (row-level security enforces the same in SQL),</item>
/// <item>soft-deleted entities are hidden by default,</item>
/// <item><see cref="Entity.RowVersion"/> is a SQL <c>rowversion</c> concurrency token,</item>
/// <item>timestamps are <c>datetimeoffset(3)</c>.</item>
/// </list>
/// </summary>
public abstract class ModuleDbContext(DbContextOptions options, ICurrentUser currentUser) : DbContext(options)
{
    /// <summary>SQL schema owned by the module, e.g. <c>offers</c>.</summary>
    public abstract string Schema { get; }

    /// <summary>Current user ID used by the global query filters (evaluated per query).</summary>
    protected Guid? CurrentUserId => currentUser.UserId;

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        ArgumentNullException.ThrowIfNull(modelBuilder);

        modelBuilder.HasDefaultSchema(Schema);
        modelBuilder.ApplyConfigurationsFromAssembly(GetType().Assembly);

        foreach (var entityType in modelBuilder.Model.GetEntityTypes().Where(type => type.BaseType is null))
        {
            ApplyEntityConventions(modelBuilder, entityType);
        }
    }

    protected override void ConfigureConventions(ModelConfigurationBuilder configurationBuilder)
    {
        ArgumentNullException.ThrowIfNull(configurationBuilder);
        configurationBuilder.Properties<DateTimeOffset>().HavePrecision(3);
        configurationBuilder.Properties<string>().HaveMaxLength(400);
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
            builder.Property(nameof(Entity.RowVersion))
                .IsRowVersion()
                .HasConversion(new NumberToBytesConverter<ulong>());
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
