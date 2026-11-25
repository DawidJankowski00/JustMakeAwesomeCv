using System.Net.Mail;
using Jmac.Api.Auth;
using Jmac.Endpoints;
using Jmac.Modules.Identity.Domain;
using Jmac.Modules.Identity.Persistence;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;

namespace Jmac.Api.Local;

/// <summary>The name, e-mail and language the user types on the desktop app's first-run page.</summary>
public sealed record UpdateLocalOwnerRequest(string DisplayName, string? Email, string PreferredLanguage);

/// <summary>The local owner's profile: set from the desktop app (owner token only), read through <c>GET /me</c>.</summary>
internal static class LocalOwnerEndpoints
{
    public const int MaxDisplayNameLength = 200;
    public const int MaxEmailLength = 254;

    public static void MapLocalOwnerEndpoints(this RouteGroupBuilder local)
    {
        local.MapPut("/owner", UpdateOwnerAsync)
            .RequireAuthorization(LocalNetwork.OwnerOnlyPolicy)
            .WithName("UpdateLocalOwner")
            .WithSummary("Sets the local owner's name, e-mail and preferred language.");
    }

    private static async Task<Results<NoContent, ValidationProblem, ProblemHttpResult>> UpdateOwnerAsync(
        UpdateLocalOwnerRequest request,
        IdentityDbContext db,
        CancellationToken cancellationToken)
    {
        var errors = Validate(request);
        if (errors.Count > 0)
        {
            return TypedResults.ValidationProblem(errors);
        }

        var owner = await db.Users.FirstOrDefaultAsync(u => u.ExternalSubjectId == LocalTokenIssuer.OwnerSubject, cancellationToken);
        if (owner is null)
        {
            return TypedResults.Problem(
                detail: "The local owner does not exist yet.",
                statusCode: StatusCodes.Status404NotFound,
                extensions: new Dictionary<string, object?> { [ErrorResults.CodeExtension] = "local_owner_not_found" });
        }

        owner.ChangeProfile(request.DisplayName, request.Email);
        owner.ChangePreferredLanguage(request.PreferredLanguage);
        await db.SaveChangesAsync(cancellationToken);
        return TypedResults.NoContent();
    }

    private static Dictionary<string, string[]> Validate(UpdateLocalOwnerRequest? request)
    {
        var errors = new Dictionary<string, string[]>(StringComparer.Ordinal);
        if (request is null)
        {
            errors["body"] = ["A body is required."];
            return errors;
        }

        if (string.IsNullOrWhiteSpace(request.DisplayName) || request.DisplayName.Trim().Length > MaxDisplayNameLength)
        {
            errors[nameof(request.DisplayName)] = [$"A name of 1 to {MaxDisplayNameLength} characters is required."];
        }

        if (!string.IsNullOrWhiteSpace(request.Email) && !IsEmail(request.Email.Trim()))
        {
            errors[nameof(request.Email)] = ["The e-mail address is not valid."];
        }

        if (!Languages.IsSupported(request.PreferredLanguage))
        {
            errors[nameof(request.PreferredLanguage)] = ["Supported languages: pl, en."];
        }

        return errors;
    }

    private static bool IsEmail(string value) =>
        value.Length <= MaxEmailLength && MailAddress.TryCreate(value, out var address) && address.Address == value;
}
