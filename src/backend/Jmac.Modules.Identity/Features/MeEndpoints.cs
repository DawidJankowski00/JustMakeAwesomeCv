using FluentValidation;
using Jmac.Endpoints;
using Jmac.Modules.Identity.Domain;
using Jmac.Modules.Identity.Persistence;
using Jmac.SharedKernel.Users;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;

namespace Jmac.Modules.Identity.Features;

public sealed record SettingsResponse(string DefaultCvLanguage, string DefaultTemplate, Theme Theme, IReadOnlyList<string> FolderTemplate);

public sealed record MeResponse(
    Guid Id,
    string? Email,
    string? DisplayName,
    string PreferredLanguage,
    int AiDailyRequestQuota,
    SettingsResponse Settings);

public sealed record UpdateSettingsRequest(
    string DefaultCvLanguage,
    string DefaultTemplate,
    Theme Theme,
    IReadOnlyList<string> FolderTemplate,
    string? PreferredLanguage);

public sealed class UpdateSettingsRequestValidator : AbstractValidator<UpdateSettingsRequest>
{
    public UpdateSettingsRequestValidator()
    {
        RuleFor(r => r.DefaultCvLanguage).Must(Languages.IsSupported).WithMessage("Supported languages: pl, en.");
        RuleFor(r => r.PreferredLanguage).Must(Languages.IsSupported).When(r => r.PreferredLanguage is not null)
            .WithMessage("Supported languages: pl, en.");
        RuleFor(r => r.DefaultTemplate).NotEmpty().MaximumLength(50).Matches("^[a-z0-9-]+$");
        RuleFor(r => r.Theme).IsInEnum();
        RuleFor(r => r.FolderTemplate).NotNull().Must(folders => folders.Count is > 0 and <= 20)
            .WithMessage("Between 1 and 20 folders are required.");
        RuleForEach(r => r.FolderTemplate).NotEmpty().MaximumLength(80)
            .Must(name => name.IndexOfAny(Path.GetInvalidFileNameChars()) < 0 && name.IndexOfAny(['/', '\\', ':', '*', '?', '"', '<', '>', '|']) < 0)
            .WithMessage("Folder names cannot contain characters that are invalid in file names.");
    }
}

internal static class MeEndpoints
{
    public static RouteGroupBuilder MapMeEndpoints(this RouteGroupBuilder group)
    {
        var me = group.MapGroup("/me").WithTags("Account").RequireAuthorization();

        me.MapGet("/", GetMeAsync)
            .WithName("GetMe")
            .WithSummary("Returns the signed-in user and their settings.");

        me.MapPut("/settings", UpdateSettingsAsync)
            .WithName("UpdateSettings")
            .WithSummary("Replaces the user's settings.")
            .Validate<UpdateSettingsRequest>();

        return group;
    }

    private static async Task<Results<Ok<MeResponse>, NotFound>> GetMeAsync(
        IdentityDbContext db, ICurrentUser currentUser, CancellationToken cancellationToken)
    {
        var userId = currentUser.RequiredUserId;
        var user = await db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.Id == userId, cancellationToken);
        if (user is null)
        {
            return TypedResults.NotFound();
        }

        var settings = await db.UserSettings.AsNoTracking().FirstOrDefaultAsync(cancellationToken) ?? new UserSettings(userId);
        return TypedResults.Ok(ToResponse(user, settings));
    }

    private static async Task<Ok<MeResponse>> UpdateSettingsAsync(
        UpdateSettingsRequest request, IdentityDbContext db, ICurrentUser currentUser, CancellationToken cancellationToken)
    {
        var userId = currentUser.RequiredUserId;
        var user = await db.Users.FirstAsync(u => u.Id == userId, cancellationToken);
        var settings = await db.UserSettings.FirstOrDefaultAsync(cancellationToken);
        if (settings is null)
        {
            settings = new UserSettings(userId);
            db.UserSettings.Add(settings);
        }

        settings.Update(request.DefaultCvLanguage, request.DefaultTemplate, request.Theme, request.FolderTemplate);
        if (request.PreferredLanguage is not null)
        {
            user.ChangePreferredLanguage(request.PreferredLanguage);
        }

        await db.SaveChangesAsync(cancellationToken);
        return TypedResults.Ok(ToResponse(user, settings));
    }

    private static MeResponse ToResponse(User user, UserSettings settings) => new(
        user.Id,
        user.Email,
        user.DisplayName,
        user.PreferredLanguage,
        user.AiDailyRequestQuota,
        new SettingsResponse(settings.DefaultCvLanguage, settings.DefaultTemplate, settings.Theme, settings.FolderTemplate));
}
