using Jmac.Desktop.Core.Accounts;

namespace Jmac.Desktop.Infrastructure.IntegrationTests;

/// <summary>A signed-in session with a fixed access token.</summary>
internal sealed class TokenAuth(string token) : IAuthService
{
    public SignInMethods Methods => new(false, false);

    public Account? Current => new("ada@example.com", null, SignInMethod.Microsoft);

    public Task<bool> RestoreAsync(CancellationToken cancellationToken) => Task.FromResult(true);

    public Task<Account> SignInWithMicrosoftAsync(CancellationToken cancellationToken) => throw new NotSupportedException();

    public Task<Account> SignInForDevelopmentAsync(string email, CancellationToken cancellationToken) => throw new NotSupportedException();

    public Task SignOutAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    public Task<string?> GetAccessTokenAsync(CancellationToken cancellationToken) => Task.FromResult<string?>(token);
}
