namespace Jmac.SharedKernel;

/// <summary>
/// Creates identifiers for new entities. Implementations must return time-ordered values so that
/// records created offline (desktop, extension) never collide and clustered indexes stay compact.
/// </summary>
public interface IIdGenerator
{
    Guid NewId();
}
