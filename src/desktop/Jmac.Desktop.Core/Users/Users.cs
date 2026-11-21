namespace Jmac.Desktop.Core.Users;

/// <summary>The user as the API knows them.</summary>
public sealed record CurrentUser(Guid Id, string? Email, string? DisplayName, string PreferredLanguage, int AiDailyRequestQuota);

/// <summary>The API could not be reached (offline, or the server is starting).</summary>
public sealed class ApiUnavailableException(string message, Exception? inner = null) : Exception(message, inner);

/// <summary>The API no longer accepts the session: the user has to sign in again.</summary>
public sealed class SessionExpiredException(string message, Exception? inner = null) : Exception(message, inner);

/// <summary>Reads the signed-in user from the API.</summary>
public interface IUserClient
{
    /// <exception cref="ApiUnavailableException">The API could not be reached.</exception>
    /// <exception cref="SessionExpiredException">The session is no longer valid.</exception>
    Task<CurrentUser> GetCurrentUserAsync(CancellationToken cancellationToken);
}
