namespace Jmac.SharedKernel.Users;

/// <summary>
/// Data that belongs to a single user. Every table of such entities has a <c>UserId</c> column that is
/// filtered by EF Core and protected by row-level security in the database.
/// </summary>
public interface IUserOwned
{
    Guid UserId { get; }
}
