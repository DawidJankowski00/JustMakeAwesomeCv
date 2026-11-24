using System.Net;
using Jmac.Api.IntegrationTests.Infrastructure;
using Jmac.Modules.Offers.Domain;
using Jmac.Modules.Offers.Features;

namespace Jmac.Api.IntegrationTests;

public sealed class ReminderEndpointTests(ApiFactory factory)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static async Task<OfferDetails> CreateOfferAsync(HttpClient client, string title = ".NET Developer") =>
        await (await client.PostJsonAsync("/api/v1/offers", new CreateOfferRequest(null, title, "Acme"))).ReadJsonAsync<OfferDetails>();

    [Fact]
    public async Task A_reminder_is_added_listed_in_order_marked_done_and_deleted()
    {
        var client = factory.CreateClientForNewUser();
        var offer = await CreateOfferAsync(client);
        var soon = DateTimeOffset.UtcNow.AddDays(2);

        var later = await client.PostJsonAsync($"/api/v1/offers/{offer.Id}/reminders", new CreateReminderRequest(soon.AddDays(5), "Ask about the decision"));
        var first = await client.PostJsonAsync($"/api/v1/offers/{offer.Id}/reminders", new CreateReminderRequest(soon, "  Send the task  ", ChangeSource.Mcp));

        Assert.Equal(HttpStatusCode.Created, first.StatusCode);
        var created = await first.ReadJsonAsync<ReminderResponse>();
        Assert.Equal(("Send the task", ChangeSource.Mcp, offer.Id), (created.Text, created.Source, created.OfferId));
        Assert.Null(created.DoneAt);

        var listed = await client.GetJsonAsync<List<ReminderResponse>>($"/api/v1/offers/{offer.Id}/reminders");
        Assert.Equal(["Send the task", "Ask about the decision"], listed.Select(r => r.Text));

        var done = await (await client.PostAsync(new Uri($"/api/v1/reminders/{created.Id}/done", UriKind.Relative), null, Ct)).ReadJsonAsync<ReminderResponse>();
        Assert.NotNull(done.DoneAt);

        var deleted = await client.DeleteAsync(new Uri($"/api/v1/reminders/{(await later.ReadJsonAsync<ReminderResponse>()).Id}", UriKind.Relative), Ct);
        Assert.Equal(HttpStatusCode.NoContent, deleted.StatusCode);
        Assert.Equal([created.Id], (await client.GetJsonAsync<List<ReminderResponse>>($"/api/v1/offers/{offer.Id}/reminders")).Select(r => r.Id));
    }

    [Fact]
    public async Task Wrong_reminders_and_other_users_offers_are_refused_and_an_offline_id_is_kept()
    {
        var client = factory.CreateClientForNewUser();
        var offer = await CreateOfferAsync(client);
        var url = $"/api/v1/offers/{offer.Id}/reminders";

        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostJsonAsync(url, new CreateReminderRequest(DateTimeOffset.UtcNow.AddDays(1), "  "))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostJsonAsync(url, new CreateReminderRequest(DateTimeOffset.UtcNow.AddDays(1), new string('r', OfferReminder.MaxTextLength + 1)))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostJsonAsync(url, new CreateReminderRequest(DateTimeOffset.UtcNow.AddYears(3), "Too far"))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostJsonAsync(url, new CreateReminderRequest(DateTimeOffset.UtcNow.AddDays(-40), "Too old"))).StatusCode);

        // Made offline with its own ID: the same ID again is a conflict, not a second reminder.
        var id = Guid.CreateVersion7();
        var offline = await client.PostJsonAsync(url, new CreateReminderRequest(DateTimeOffset.UtcNow.AddDays(-2), "Made on the train", ChangeSource.Desktop, id));
        Assert.Equal(id, (await offline.ReadJsonAsync<ReminderResponse>()).Id);
        Assert.Equal(HttpStatusCode.Conflict, (await client.PostJsonAsync(url, new CreateReminderRequest(DateTimeOffset.UtcNow.AddDays(1), "Again", ChangeSource.Desktop, id))).StatusCode);

        var stranger = factory.CreateClientForNewUser();
        Assert.Equal(HttpStatusCode.NotFound, (await stranger.PostJsonAsync(url, new CreateReminderRequest(DateTimeOffset.UtcNow.AddDays(1), "Mine now"))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await stranger.GetAsync(new Uri(url, UriKind.Relative), Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await stranger.PostAsync(new Uri($"/api/v1/reminders/{id}/done", UriKind.Relative), null, Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await stranger.DeleteAsync(new Uri($"/api/v1/reminders/{id}", UriKind.Relative), Ct)).StatusCode);
    }

    [Fact]
    public async Task Deleting_an_offer_deletes_its_reminders()
    {
        var client = factory.CreateClientForNewUser();
        var offer = await CreateOfferAsync(client);
        var reminder = await (await client.PostJsonAsync($"/api/v1/offers/{offer.Id}/reminders", new CreateReminderRequest(DateTimeOffset.UtcNow.AddDays(1), "Call back"))).ReadJsonAsync<ReminderResponse>();

        await client.DeleteAsync(new Uri($"/api/v1/offers/{offer.Id}", UriKind.Relative), Ct);

        Assert.Equal(HttpStatusCode.NotFound, (await client.PostAsync(new Uri($"/api/v1/reminders/{reminder.Id}/done", UriKind.Relative), null, Ct)).StatusCode);
    }
}
