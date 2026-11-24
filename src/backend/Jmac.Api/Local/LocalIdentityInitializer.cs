using Jmac.Api.Auth;
using Jmac.Modules.Identity.Features;
using Jmac.Modules.Identity.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Jmac.Api.Local;

/// <summary>
/// First-start initializer for the local edition: creates the persistent signing key, the local client
/// secret and the local owner account (<c>local|owner</c>), and loads active clients and paired extension
/// origins into memory. Safe to run across restarts and parallel starts.
/// </summary>
internal sealed class LocalIdentityInitializer(
    LocalClientSecretStore secretStore,
    LocalTokenIssuer tokenIssuer,
    LocalClientStateStore clientState,
    LocalOriginRegistry originRegistry,
    IServiceScopeFactory scopeFactory)
{
    private const int MaxDisplayNameLength = 200;

    public async Task InitializeAsync(CancellationToken cancellationToken)
    {
        secretStore.EnsureCreated();
        _ = tokenIssuer.SigningKey;

        await using var scope = scopeFactory.CreateAsyncScope();
        var provisioning = scope.ServiceProvider.GetRequiredService<UserProvisioning>();
        await provisioning.EnsureUserAsync(
            LocalTokenIssuer.OwnerSubject,
            email: null,
            displayName: DefaultOwnerName(),
            cancellationToken);

        var db = scope.ServiceProvider.GetRequiredService<IdentityDbContext>();
        var activeClients = await db.LocalClients
            .AsNoTracking()
            .Where(c => c.RevokedAt == null)
            .ToListAsync(cancellationToken);
        clientState.Hydrate(activeClients, originRegistry);
    }

    public static string DefaultOwnerName()
    {
        var userName = Environment.UserName?.Trim();
        if (string.IsNullOrEmpty(userName))
        {
            return "Local User";
        }

        return userName.Length > MaxDisplayNameLength ? userName[..MaxDisplayNameLength] : userName;
    }
}
