using FluentValidation;
using Jmac.Endpoints;
using Jmac.Modules.Offers.Domain;
using Jmac.Modules.Offers.Persistence;
using Jmac.SharedKernel;
using Jmac.SharedKernel.Results;
using Jmac.SharedKernel.Users;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace Jmac.Modules.Offers.Features;

/// <summary>A reminder of an offer; <see cref="Id"/> may come from an offline client (UUIDv7).</summary>
public sealed record CreateReminderRequest(DateTimeOffset DueAt, string Text, ChangeSource Source = ChangeSource.Api, Guid? Id = null);

public sealed record ReminderResponse(
    Guid Id, Guid OfferId, DateTimeOffset DueAt, string Text, DateTimeOffset? DoneAt, ChangeSource Source, DateTimeOffset CreatedAt);

public sealed class CreateReminderRequestValidator : AbstractValidator<CreateReminderRequest>
{
    public CreateReminderRequestValidator()
    {
        RuleFor(r => r.Text).NotEmpty().MaximumLength(OfferReminder.MaxTextLength).Must(text => !string.IsNullOrWhiteSpace(text));
        RuleFor(r => r.Source).IsInEnum();
        RuleFor(r => r.Id).Must(id => id!.Value.Version == 7).When(r => r.Id is not null)
            .WithMessage("Client-generated IDs must be UUID version 7.");
    }
}

internal static class ReminderEndpoints
{
    /// <summary>How far a reminder may be (an offline client's clock is not checked more closely).</summary>
    public static readonly TimeSpan MaxAhead = TimeSpan.FromDays(366 * 2);

    /// <summary>How far in the past a new reminder may be (one made offline a while ago).</summary>
    public static readonly TimeSpan MaxBehind = TimeSpan.FromDays(31);

    public static RouteGroupBuilder MapReminderEndpoints(this RouteGroupBuilder api)
    {
        var offers = api.MapGroup("/offers/{offerId:guid}/reminders").WithTags("Reminders").RequireAuthorization();
        offers.MapGet("/", ListAsync).WithName("ListReminders").Produces<List<ReminderResponse>>().ProducesProblem(StatusCodes.Status404NotFound);
        offers.MapPost("/", CreateAsync).WithName("CreateReminder").Validate<CreateReminderRequest>().Idempotent()
            .Produces<ReminderResponse>(StatusCodes.Status201Created)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

        var reminders = api.MapGroup("/reminders").WithTags("Reminders").RequireAuthorization();
        reminders.MapPost("/{id:guid}/done", CompleteAsync).WithName("CompleteReminder").Idempotent()
            .Produces<ReminderResponse>().ProducesProblem(StatusCodes.Status404NotFound);
        reminders.MapDelete("/{id:guid}", DeleteAsync).WithName("DeleteReminder").Idempotent()
            .Produces(StatusCodes.Status204NoContent).ProducesProblem(StatusCodes.Status404NotFound);
        return api;
    }

    public static ReminderResponse ToResponse(OfferReminder reminder) =>
        new(reminder.Id, reminder.OfferId, reminder.DueAt, reminder.Text, reminder.DoneAt, reminder.Source, reminder.CreatedAt);

    private static async Task<IResult> ListAsync(Guid offerId, OffersDbContext db, CancellationToken cancellationToken)
    {
        if (!await db.Offers.AnyAsync(o => o.Id == offerId, cancellationToken))
        {
            return OfferEndpoints.NotFound(offerId).ToProblem();
        }

        var reminders = await db.Reminders.AsNoTracking().Where(r => r.OfferId == offerId).OrderBy(r => r.DueAt).ToListAsync(cancellationToken);
        return TypedResults.Ok(reminders.Select(ToResponse).ToList());
    }

    private static async Task<IResult> CreateAsync(
        Guid offerId,
        CreateReminderRequest request,
        OffersDbContext db,
        ICurrentUser currentUser,
        IIdGenerator ids,
        TimeProvider time,
        CancellationToken cancellationToken)
    {
        if (!await db.Offers.AnyAsync(o => o.Id == offerId, cancellationToken))
        {
            return OfferEndpoints.NotFound(offerId).ToProblem();
        }

        var now = time.GetUtcNow();
        if (request.DueAt < now - MaxBehind || request.DueAt > now + MaxAhead)
        {
            return Error.Validation("reminder_due_invalid", "A reminder is due within two years (or up to a month ago, when made offline).").ToProblem();
        }

        var reminder = new OfferReminder(request.Id ?? ids.NewId(), currentUser.RequiredUserId, offerId, request.DueAt, request.Text, request.Source);
        db.Reminders.Add(reminder);
        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException exception) when (exception.InnerException is SqlException { Number: 2601 or 2627 })
        {
            return Error.Conflict("reminder_id_taken", "A reminder with this ID already exists.").ToProblem();
        }

        return TypedResults.Created($"/api/v1/offers/{offerId}/reminders", ToResponse(reminder));
    }

    private static async Task<IResult> CompleteAsync(Guid id, OffersDbContext db, TimeProvider time, CancellationToken cancellationToken)
    {
        var reminder = await db.Reminders.FirstOrDefaultAsync(r => r.Id == id, cancellationToken);
        if (reminder is null)
        {
            return NotFound(id).ToProblem();
        }

        reminder.Complete(time.GetUtcNow());
        await db.SaveChangesAsync(cancellationToken);
        return TypedResults.Ok(ToResponse(reminder));
    }

    private static async Task<IResult> DeleteAsync(Guid id, OffersDbContext db, TimeProvider time, CancellationToken cancellationToken)
    {
        var reminder = await db.Reminders.FirstOrDefaultAsync(r => r.Id == id, cancellationToken);
        if (reminder is null)
        {
            return NotFound(id).ToProblem();
        }

        reminder.MarkDeleted(time.GetUtcNow());
        await db.SaveChangesAsync(cancellationToken);
        return TypedResults.NoContent();
    }

    private static Error NotFound(Guid id) => Error.NotFound("reminder_not_found", $"Reminder {id} was not found.");
}
