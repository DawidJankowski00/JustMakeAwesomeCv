using System.Net;
using System.Text.Json;
using Jmac.Api.IntegrationTests.Infrastructure;

namespace Jmac.Api.IntegrationTests;

public sealed class OpenApiTests(ApiFactory factory)
{
    private readonly HttpClient _client = factory.CreateClient();

    [Fact]
    public async Task Document_describes_the_v1_endpoints()
    {
        var response = await _client.GetAsync(new Uri("/openapi/v1.json", UriKind.Relative), TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
        Assert.True(document.RootElement.GetProperty("paths").TryGetProperty("/api/v1/me", out _));
    }

    [Fact]
    public async Task Every_operation_documents_its_success_response()
    {
        // The web client's types are generated from this document: an operation without a typed success
        // response would leave the client without a result type.
        using var document = JsonDocument.Parse(await _client.GetStringAsync(new Uri("/openapi/v1.json", UriKind.Relative), TestContext.Current.CancellationToken));
        var missing = new List<string>();
        foreach (var path in document.RootElement.GetProperty("paths").EnumerateObject())
        {
            foreach (var operation in path.Value.EnumerateObject().Where(o => o.Value.ValueKind == JsonValueKind.Object && o.Value.TryGetProperty("responses", out _)))
            {
                var documented = operation.Value.GetProperty("responses").EnumerateObject().Any(response =>
                    response.Name == "204" || (response.Name.StartsWith('2') && response.Value.TryGetProperty("content", out _)));
                if (!documented)
                {
                    missing.Add($"{operation.Name.ToUpperInvariant()} {path.Name}");
                }
            }
        }

        Assert.Empty(missing);
    }
}
