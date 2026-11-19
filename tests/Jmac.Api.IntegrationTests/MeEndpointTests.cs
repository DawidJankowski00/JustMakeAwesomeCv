using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Jmac.Api.Endpoints;
using Jmac.Api.IntegrationTests.Infrastructure;

namespace Jmac.Api.IntegrationTests;

public sealed class MeEndpointTests(ApiFactory factory)
{
    private static readonly Uri MeUri = new("/api/v1/me", UriKind.Relative);

    private readonly HttpClient _client = factory.CreateClient();

    [Fact]
    public async Task Returns_401_without_a_token()
    {
        var response = await _client.GetAsync(MeUri, TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task Returns_401_for_a_token_with_an_invalid_signature()
    {
        var token = TestTokens.For("user-1");
        var tampered = string.Concat(token.AsSpan(0, token.Length - 4), "AAAA");

        var response = await SendAsync(tampered);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task Returns_401_for_a_token_issued_for_another_audience()
    {
        var response = await SendAsync(TestTokens.For("user-1", audience: "api://someone-else"));

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task Returns_the_signed_in_identity()
    {
        var subject = Guid.CreateVersion7().ToString();
        var token = TestTokens.For(subject, "Test User", "test.user@example.test", TestTokens.Audience, "cv.readwrite", "offers.readwrite");

        var response = await SendAsync(token);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var me = await response.Content.ReadFromJsonAsync<MeResponse>(TestContext.Current.CancellationToken);
        Assert.NotNull(me);
        Assert.Equal(subject, me.Subject);
        Assert.Equal("Test User", me.Name);
        Assert.Equal("test.user@example.test", me.Email);
        Assert.Equal(["cv.readwrite", "offers.readwrite"], me.Scopes);
    }

    private async Task<HttpResponseMessage> SendAsync(string token)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, MeUri);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return await _client.SendAsync(request, TestContext.Current.CancellationToken);
    }
}
