using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Jmac.Api.IntegrationTests.Infrastructure;
using Jmac.Endpoints;
using Jmac.Modules.Cv.Domain;
using Jmac.Modules.Cv.Features;
using Jmac.Modules.Offers.Domain;
using Jmac.Modules.Offers.Features;
using Jmac.Modules.Profile.Features;

namespace Jmac.Api.IntegrationTests;

/// <summary>
/// End-to-end verification that the EF Core <c>UserId</c> query filters prevent a second authenticated user from
/// reading or modifying another user's offers, files, reminders, CVs or profile entries.
/// </summary>
public sealed class CrossUserIsolationTests(ApiFactory factory)
{
    private static readonly byte[] SamplePdf = Encoding.ASCII.GetBytes("%PDF-1.7\n% owner private file\n%%EOF\n");

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Second_user_cannot_read_or_change_first_users_offers_files_reminders_cvs_or_profile()
    {
        using var owner = factory.CreateClientForNewUser();
        using var stranger = factory.CreateClientForNewUser();

        // 1. Offer + file + reminder owned by the first user.
        var offerResponse = await owner.PostJsonAsync(
            "/api/v1/offers",
            new CreateOfferRequest(null, "Private Senior .NET Engineer", "Secret Corp"));
        Assert.Equal(HttpStatusCode.Created, offerResponse.StatusCode);
        var offer = await offerResponse.ReadJsonAsync<OfferDetails>();

        var uploadResponse = await owner.PostJsonAsync(
            $"/api/v1/offers/{offer.Id}/files/upload-url",
            new RequestUploadRequest(
                offer.Folders[0].Id,
                "private-cv.pdf",
                SamplePdf.Length,
                Convert.ToHexStringLower(SHA256.HashData(SamplePdf))));
        Assert.Equal(HttpStatusCode.OK, uploadResponse.StatusCode);
        var upload = await uploadResponse.ReadJsonAsync<UploadUrlResponse>();

        using (var storage = factory.CreateClient())
        using (var content = new ByteArrayContent(SamplePdf))
        {
            content.Headers.ContentType = new MediaTypeHeaderValue("application/pdf");
            using var put = new HttpRequestMessage(HttpMethod.Put, upload.UploadUrl) { Content = content };
            Assert.Equal(HttpStatusCode.Created, (await storage.SendAsync(put, Ct)).StatusCode);
        }

        Assert.Equal(HttpStatusCode.OK, (await owner.PostJsonAsync<object?>($"/api/v1/files/{upload.FileId}/confirm", null)).StatusCode);

        var reminderResponse = await owner.PostJsonAsync(
            $"/api/v1/offers/{offer.Id}/reminders",
            new CreateReminderRequest(DateTimeOffset.UtcNow.AddDays(3), "Follow up privately"));
        Assert.Equal(HttpStatusCode.Created, reminderResponse.StatusCode);
        var reminder = await reminderResponse.ReadJsonAsync<ReminderResponse>();

        // 2. CV owned by the first user.
        var cvContent = JsonDocument.Parse("""{"settings":{"language":"en","template":"awesome"},"personal":{"name":"Owner"},"summary":"Private summary"}""").RootElement.Clone();
        var cvResponse = await owner.PostJsonAsync("/api/v1/cvs", new CreateCvRequest("Private CV", cvContent));
        Assert.Equal(HttpStatusCode.Created, cvResponse.StatusCode);
        var cv = await cvResponse.ReadJsonAsync<CvResponse>();

        // 3. Profile experience owned by the first user.
        var expResponse = await owner.PostJsonAsync(
            "/api/v1/profile/experiences",
            new ExperienceRequest(
                "Staff Engineer",
                "Secret Corp",
                null,
                "2022",
                "present",
                null,
                null,
                null,
                ".NET",
                0,
                [new TextItemRequest(null, "Budowa prywatnych systemów", "Built private systems")]));
        Assert.Equal(HttpStatusCode.Created, expResponse.StatusCode);
        var experience = await expResponse.ReadJsonAsync<ExperienceResponse>();

        // --- Stranger tries to read or mutate offers ---
        var strangerOffers = await stranger.GetJsonAsync<JsonElement>("/api/v1/offers");
        Assert.Equal(0, strangerOffers.GetProperty("items").GetArrayLength());
        Assert.Equal(HttpStatusCode.NotFound, (await stranger.GetAsync(new Uri($"/api/v1/offers/{offer.Id}", UriKind.Relative), Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await stranger.PostJsonAsync($"/api/v1/offers/{offer.Id}/stage", new ChangeStageRequest(StageId.Rejected))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await stranger.DeleteAsync(new Uri($"/api/v1/offers/{offer.Id}", UriKind.Relative), Ct)).StatusCode);

        // --- Stranger tries to read, upload, download or delete files ---
        Assert.Equal(HttpStatusCode.NotFound, (await stranger.GetAsync(new Uri($"/api/v1/offers/{offer.Id}/files", UriKind.Relative), Ct)).StatusCode);
        Assert.Equal(
            HttpStatusCode.NotFound,
            (await stranger.PostJsonAsync(
                $"/api/v1/offers/{offer.Id}/files/upload-url",
                new RequestUploadRequest(offer.Folders[0].Id, "injected.pdf", SamplePdf.Length, Convert.ToHexStringLower(SHA256.HashData(SamplePdf))))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await stranger.GetAsync(new Uri($"/api/v1/files/{upload.FileId}/download-url", UriKind.Relative), Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await stranger.DeleteAsync(new Uri($"/api/v1/files/{upload.FileId}", UriKind.Relative), Ct)).StatusCode);

        // --- Stranger tries to read, create, complete or delete reminders ---
        Assert.Equal(HttpStatusCode.NotFound, (await stranger.GetAsync(new Uri($"/api/v1/offers/{offer.Id}/reminders", UriKind.Relative), Ct)).StatusCode);
        Assert.Equal(
            HttpStatusCode.NotFound,
            (await stranger.PostJsonAsync(
                $"/api/v1/offers/{offer.Id}/reminders",
                new CreateReminderRequest(DateTimeOffset.UtcNow.AddDays(1), "Injected reminder"))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await stranger.PostAsync(new Uri($"/api/v1/reminders/{reminder.Id}/done", UriKind.Relative), null, Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await stranger.DeleteAsync(new Uri($"/api/v1/reminders/{reminder.Id}", UriKind.Relative), Ct)).StatusCode);

        // --- Stranger tries to read, update, restore or delete CVs ---
        Assert.Empty(await stranger.GetJsonAsync<List<CvSummary>>("/api/v1/cvs"));
        Assert.Equal(HttpStatusCode.NotFound, (await stranger.GetAsync(new Uri($"/api/v1/cvs/{cv.Id}", UriKind.Relative), Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await stranger.PutJsonAsync($"/api/v1/cvs/{cv.Id}", new UpdateCvRequest("Hijacked", cvContent, "tamper"))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await stranger.GetAsync(new Uri($"/api/v1/cvs/{cv.Id}/versions", UriKind.Relative), Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await stranger.PostJsonAsync<object?>($"/api/v1/cvs/{cv.Id}/versions/1/restore", null)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await stranger.PostJsonAsync($"/api/v1/cvs/{cv.Id}/edits", new EditCvRequest([new CvEdit(CvEditOperation.Set, "summary", cvContent)]))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await stranger.PostJsonAsync<object?>($"/api/v1/cvs/{cv.Id}/undo", null)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await stranger.PostJsonAsync<object?>($"/api/v1/cvs/{cv.Id}/redo", null)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await stranger.DeleteAsync(new Uri($"/api/v1/cvs/{cv.Id}", UriKind.Relative), Ct)).StatusCode);

        // --- Stranger tries to read, update or delete profile entries ---
        var strangerProfile = await stranger.GetJsonAsync<ProfileResponse>("/api/v1/profile");
        Assert.Empty(strangerProfile.Experiences);
        Assert.Equal(
            HttpStatusCode.NotFound,
            (await stranger.PutJsonAsync(
                $"/api/v1/profile/experiences/{experience.Id}",
                new ExperienceRequest("Hijacked", "Evil", null, "2020", "2021", null, null, null, null, 0, []))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await stranger.DeleteAsync(new Uri($"/api/v1/profile/experiences/{experience.Id}", UriKind.Relative), Ct)).StatusCode);

        // --- Owner's data remains intact ---
        Assert.Equal("Private Senior .NET Engineer", (await owner.GetJsonAsync<OfferDetails>($"/api/v1/offers/{offer.Id}")).Title);
        Assert.Single(await owner.GetJsonAsync<List<FileResponse>>($"/api/v1/offers/{offer.Id}/files"));
        Assert.Single(await owner.GetJsonAsync<List<ReminderResponse>>($"/api/v1/offers/{offer.Id}/reminders"));
        Assert.Equal("Private CV", (await owner.GetJsonAsync<CvResponse>($"/api/v1/cvs/{cv.Id}")).Name);
        Assert.Single((await owner.GetJsonAsync<ProfileResponse>("/api/v1/profile")).Experiences);
    }
}
