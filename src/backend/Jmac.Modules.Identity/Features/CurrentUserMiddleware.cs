using System.Security.Claims;
using Jmac.Infrastructure.Users;
using Microsoft.AspNetCore.Http;

namespace Jmac.Modules.Identity.Features;

/// <summary>
/// After authentication, resolves (or provisions) the internal user for the token subject and stores it
/// in the scoped <see cref="CurrentUser"/> used by query filters and row-level security.
/// </summary>
public sealed class CurrentUserMiddleware(RequestDelegate next)
{
    public async Task InvokeAsync(HttpContext context, UserProvisioning provisioning, CurrentUser currentUser)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(provisioning);
        ArgumentNullException.ThrowIfNull(currentUser);

        var principal = context.User;
        if (principal.Identity?.IsAuthenticated == true
            && (principal.FindFirstValue("oid") ?? principal.FindFirstValue("sub")) is { Length: > 0 } subject)
        {
            var userId = await provisioning.EnsureUserAsync(
                subject,
                principal.FindFirstValue("email") ?? principal.FindFirstValue("preferred_username"),
                principal.FindFirstValue("name"),
                context.RequestAborted);
            currentUser.Set(userId);
        }

        await next(context);
    }
}
