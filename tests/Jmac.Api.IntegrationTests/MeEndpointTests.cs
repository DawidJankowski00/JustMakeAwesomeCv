using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Jmac.Api.IntegrationTests.Infrastructure;
using Jmac.Modules.Identity.Domain;
using Jmac.Modules.Identity.Features;

namespace Jmac.Api.IntegrationTests;

public sealed class MeEndpointTests(ApiFactory factory)
{
    private static readonly Uri MeUri = new("/api/v1/me", UriKind.Relative);
    private static readonly Uri SettingsUri = new("/api/v1/me/settings", UriKind.Relative);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Returns_401_without_a_token()
    {
        var response = await factory.CreateClient().GetAsync(MeUri, Ct);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task Returns_401_for_a_token_with_an_invalid_signature()
    {
        var token = TestTokens.For("user-1");
        var tampered = string.Concat(token.AsSpan(0, token.Length - 4), "AAAA");

        var response = await SendWithTokenAsync(tampered);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task Returns_401_for_a_token_issued_for_another_audience()
    {
        var response = await SendWithTokenAsync(TestTokens.For("user-1", audience: "api://someone-else"));

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task First_request_provisions_the_user_with_default_settings()
    {
        var client = factory.CreateClientFor($"subject-{Guid.NewGuid():N}", "Test User", "test.user@example.test");

        var me = await client.GetFromJsonAsync<MeResponse>(MeUri, HttpJson.Options, Ct);

        Assert.NotNull(me);
        Assert.NotEqual(Guid.Empty, me.Id);
        Assert.Equal(7, me.Id.Version);
        Assert.Equal("Test User", me.DisplayName);
        Assert.Equal("test.user@example.test", me.Email);
        Assert.Equal("pl", me.PreferredLanguage);
        Assert.Equal("awesome", me.Settings.DefaultTemplate);
        Assert.Equal(UserSettings.DefaultFolderTemplate, me.Settings.FolderTemplate);
    }

    [Fact]
    public async Task The_same_subject_maps_to_the_same_user()
    {
        var subject = $"subject-{Guid.NewGuid():N}";

        var first = await factory.CreateClientFor(subject).GetFromJsonAsync<MeResponse>(MeUri, HttpJson.Options, Ct);
        var second = await factory.CreateClientFor(subject).GetFromJsonAsync<MeResponse>(MeUri, HttpJson.Options, Ct);

        Assert.Equal(first!.Id, second!.Id);
    }

    [Fact]
    public async Task Concurrent_first_requests_create_a_single_user()
    {
        var subject = $"subject-{Guid.NewGuid():N}";

        var responses = await Task.WhenAll(Enumerable.Range(0, 5)
            .Select(_ => factory.CreateClientFor(subject).GetFromJsonAsync<MeResponse>(MeUri, HttpJson.Options, Ct)));

        Assert.Single(responses.Select(r => r!.Id).Distinct());
    }

    [Fact]
    public async Task Settings_are_saved_and_returned()
    {
        var client = factory.CreateClientForNewUser();
        var request = new UpdateSettingsRequest("en", "ats", Theme.Dark, ["CV", "Tasks", "Mail"], "en");

        var update = await client.PutAsJsonAsync(SettingsUri, request, Ct);
        var me = await client.GetFromJsonAsync<MeResponse>(MeUri, HttpJson.Options, Ct);

        Assert.Equal(HttpStatusCode.OK, update.StatusCode);
        Assert.Equal("en", me!.PreferredLanguage);
        Assert.Equal("en", me.Settings.DefaultCvLanguage);
        Assert.Equal("ats", me.Settings.DefaultTemplate);
        Assert.Equal(Theme.Dark, me.Settings.Theme);
        Assert.Equal(["CV", "Tasks", "Mail"], me.Settings.FolderTemplate);
    }

    [Fact]
    public async Task Invalid_settings_return_validation_problem_details()
    {
        var client = factory.CreateClientForNewUser();
        var request = new UpdateSettingsRequest("de", "ATS template!", Theme.Light, ["a/b"], null);

        var response = await client.PutAsJsonAsync(SettingsUri, request, Ct);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        using var problem = JsonDocument.Parse(await response.Content.ReadAsStringAsync(Ct));
        Assert.Equal("validation_failed", problem.RootElement.GetProperty("code").GetString());
        var errors = problem.RootElement.GetProperty("errors");
        Assert.True(errors.TryGetProperty("DefaultCvLanguage", out _));
        Assert.True(errors.TryGetProperty("DefaultTemplate", out _));
        Assert.True(errors.TryGetProperty("FolderTemplate[0]", out _));
    }

    private async Task<HttpResponseMessage> SendWithTokenAsync(string token)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, MeUri);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return await factory.CreateClient().SendAsync(request, Ct);
    }
}
