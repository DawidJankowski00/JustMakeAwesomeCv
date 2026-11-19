using System.Security.Claims;

namespace Jmac.Api.Endpoints;

internal static class MeEndpoints
{
    public static RouteGroupBuilder MapMeEndpoints(this RouteGroupBuilder group)
    {
        group.MapGet("/me", GetMe)
            .RequireAuthorization()
            .WithName("GetMe")
            .WithSummary("Returns the identity of the signed-in user.")
            .Produces<MeResponse>()
            .ProducesProblem(StatusCodes.Status401Unauthorized);

        return group;
    }

    private static MeResponse GetMe(ClaimsPrincipal user)
    {
        var subject = user.FindFirstValue("oid") ?? user.FindFirstValue(ClaimTypes.NameIdentifier) ?? user.FindFirstValue("sub");
        var scopes = (user.FindFirstValue("scp") ?? string.Empty)
            .Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

        return new MeResponse(
            Subject: subject ?? string.Empty,
            Name: user.FindFirstValue("name"),
            Email: user.FindFirstValue("email") ?? user.FindFirstValue(ClaimTypes.Email),
            Scopes: scopes);
    }
}

/// <summary>Identity of the signed-in user as seen by the API.</summary>
public sealed record MeResponse(string Subject, string? Name, string? Email, IReadOnlyList<string> Scopes);
