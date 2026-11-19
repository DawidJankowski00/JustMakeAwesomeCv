namespace Jmac.SharedKernel;

/// <summary>Generates RFC 9562 version 7 UUIDs using the injected <see cref="TimeProvider"/>.</summary>
public sealed class UuidV7IdGenerator(TimeProvider timeProvider) : IIdGenerator
{
    public Guid NewId() => Guid.CreateVersion7(timeProvider.GetUtcNow());
}
