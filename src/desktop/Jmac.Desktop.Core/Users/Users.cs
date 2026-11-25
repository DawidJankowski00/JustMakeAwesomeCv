namespace Jmac.Desktop.Core.Users;

/// <summary>The user as the API knows them.</summary>
public sealed record CurrentUser(Guid Id, string? Email, string? DisplayName, string PreferredLanguage, int AiDailyRequestQuota);

/// <summary>The API could not be reached (offline, or the server is starting).</summary>
public sealed class ApiUnavailableException(string message, Exception? inner = null) : Exception(message, inner);

/// <summary>
/// The API refused the request (validation, a conflict the app does not handle on its own): showing the
/// request again unchanged will not help. <see cref="Code"/> is the API's problem code, when it sent one.
/// </summary>
public sealed class ApiRejectedException(string? code, string message, Exception? inner = null) : Exception(message, inner)
{
    public string? Code { get; } = code;
}

/// <summary>The API no longer accepts the session: the user has to sign in again.</summary>
public sealed class SessionExpiredException(string message, Exception? inner = null) : Exception(message, inner);

/// <summary>What the local edition's first-run page saves: the name and e-mail for the CVs and the language.</summary>
public sealed record OwnerProfile(string DisplayName, string? Email, string PreferredLanguage);

/// <summary>Reads the signed-in user from the API.</summary>
public interface IUserClient
{
    /// <exception cref="ApiUnavailableException">The API could not be reached.</exception>
    /// <exception cref="SessionExpiredException">The session is no longer valid.</exception>
    Task<CurrentUser> GetCurrentUserAsync(CancellationToken cancellationToken);

    /// <summary>Saves the local owner's profile (local edition only).</summary>
    /// <exception cref="ApiUnavailableException">The API could not be reached.</exception>
    /// <exception cref="ApiRejectedException">The API refused the values.</exception>
    Task UpdateOwnerAsync(OwnerProfile profile, CancellationToken cancellationToken);
}
