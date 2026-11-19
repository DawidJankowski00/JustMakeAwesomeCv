namespace Jmac.SharedKernel.Users;

/// <summary>The application user on whose behalf the current request runs.</summary>
public interface ICurrentUser
{
    /// <summary>Internal user ID, or <see langword="null"/> for anonymous requests.</summary>
    Guid? UserId { get; }

    /// <summary>Returns the user ID or throws when the request is anonymous.</summary>
    Guid RequiredUserId => UserId ?? throw new InvalidOperationException("The request has no authenticated user.");
}
