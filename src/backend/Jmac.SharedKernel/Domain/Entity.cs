using Jmac.SharedKernel.Users;

namespace Jmac.SharedKernel.Domain;

/// <summary>
/// Base for persisted entities. Timestamps are maintained by the persistence layer; <see cref="RowVersion"/>
/// is a database <c>rowversion</c> used for optimistic concurrency (ETag) and incremental sync.
/// </summary>
public abstract class Entity
{
    protected Entity(Guid id)
    {
        if (id == Guid.Empty)
        {
            throw new ArgumentException("Entity ID must not be empty.", nameof(id));
        }

        Id = id;
    }

    /// <summary>Constructor for the ORM.</summary>
    protected Entity()
    {
    }

    public Guid Id { get; private init; }

    public DateTimeOffset CreatedAt { get; }

    public DateTimeOffset UpdatedAt { get; }

    public ulong RowVersion { get; }
}

/// <summary>An entity that belongs to one user (row-level security applies).</summary>
public abstract class UserOwnedEntity : Entity, IUserOwned
{
    protected UserOwnedEntity(Guid id, Guid userId)
        : base(id)
    {
        if (userId == Guid.Empty)
        {
            throw new ArgumentException("User ID must not be empty.", nameof(userId));
        }

        UserId = userId;
    }

    /// <summary>Constructor for the ORM.</summary>
    protected UserOwnedEntity()
    {
    }

    public Guid UserId { get; private init; }
}

/// <summary>
/// Entities that offline clients synchronize. Deletion is a tombstone so clients learn about it.
/// </summary>
public interface ISoftDeletable
{
    DateTimeOffset? DeletedAt { get; }

    void MarkDeleted(DateTimeOffset at);
}
