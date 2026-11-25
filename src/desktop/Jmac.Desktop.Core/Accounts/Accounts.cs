namespace Jmac.Desktop.Core.Accounts;

/// <summary>How the user signed in.</summary>
public enum SignInMethod
{
    /// <summary>External account sign-in (unused in the local edition).</summary>
    Microsoft,

    /// <summary>The local API's development sign-in (any e-mail address, Development environment only).</summary>
    Development,

    /// <summary>The local edition's owner token exchanged from <c>server/local-client.key</c>.</summary>
    Local,
}

/// <summary>The signed-in account as the sign-in provider knows it.</summary>
public sealed record Account(string? Email, string? Name, SignInMethod Method);

/// <summary>The sign-in methods this build offers (Microsoft needs an app registration in the settings).</summary>
public sealed record SignInMethods(bool Microsoft, bool Development, bool Local = false);

/// <summary>Why a sign-in did not complete.</summary>
public enum SignInFailure
{
    /// <summary>The user closed the browser or cancelled; nothing to report.</summary>
    Cancelled,

    /// <summary>The API or the identity provider could not be reached.</summary>
    Unavailable,

    /// <summary>The API refused the sign-in (e.g. an invalid e-mail address).</summary>
    Rejected,
}

/// <summary>A sign-in that did not complete.</summary>
public sealed class SignInException(SignInFailure failure, string message, Exception? inner = null) : Exception(message, inner)
{
    public SignInFailure Failure { get; } = failure;
}

/// <summary>Signs the user in and keeps the access token for API calls.</summary>
public interface IAuthService
{
    SignInMethods Methods { get; }

    /// <summary>The signed-in account, or null.</summary>
    Account? Current { get; }

    /// <summary>Signs in again without asking (a remembered Microsoft account); false when the user must sign in.</summary>
    Task<bool> RestoreAsync(CancellationToken cancellationToken);

    /// <exception cref="SignInException">The sign-in did not complete.</exception>
    Task<Account> SignInWithMicrosoftAsync(CancellationToken cancellationToken);

    /// <exception cref="SignInException">The sign-in did not complete.</exception>
    Task<Account> SignInForDevelopmentAsync(string email, CancellationToken cancellationToken);

    Task SignOutAsync(CancellationToken cancellationToken);

    /// <summary>A valid access token for the API, or null when the user is signed out (or must sign in again).</summary>
    Task<string?> GetAccessTokenAsync(CancellationToken cancellationToken);
}
