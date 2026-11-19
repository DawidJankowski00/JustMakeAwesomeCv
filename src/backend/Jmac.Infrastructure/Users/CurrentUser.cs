using Jmac.SharedKernel.Users;

namespace Jmac.Infrastructure.Users;

/// <summary>Scoped holder of the current user, filled once per request after authentication.</summary>
public sealed class CurrentUser : ICurrentUser
{
    public Guid? UserId { get; private set; }

    public void Set(Guid userId)
    {
        if (UserId is { } existing && existing != userId)
        {
            throw new InvalidOperationException("The current user is already set to a different user.");
        }

        UserId = userId;
    }
}
