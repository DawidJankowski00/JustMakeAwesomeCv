using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Jmac.Api.IntegrationTests.Infrastructure;

/// <summary>JSON helpers that use the same conventions as the API (camelCase, enums as strings).</summary>
internal static class HttpJson
{
    public static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() },
    };

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public static Task<HttpResponseMessage> PostJsonAsync<T>(this HttpClient client, string uri, T body) =>
        client.PostAsJsonAsync(new Uri(uri, UriKind.Relative), body, Options, Ct);

    public static Task<HttpResponseMessage> PutJsonAsync<T>(this HttpClient client, string uri, T body, string? ifMatch = null)
    {
        var request = new HttpRequestMessage(HttpMethod.Put, new Uri(uri, UriKind.Relative))
        {
            Content = JsonContent.Create(body, options: Options),
        };
        if (ifMatch is not null)
        {
            request.Headers.TryAddWithoutValidation("If-Match", ifMatch);
        }

        return client.SendAsync(request, Ct);
    }

    public static async Task<T> GetJsonAsync<T>(this HttpClient client, string uri)
    {
        var response = await client.GetAsync(new Uri(uri, UriKind.Relative), Ct);
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<T>(Options, Ct))!;
    }

    public static async Task<T> ReadJsonAsync<T>(this HttpResponseMessage response) =>
        (await response.Content.ReadFromJsonAsync<T>(Options, Ct))!;

    /// <summary>Reads a Problem Details response and returns its <c>code</c> extension.</summary>
    public static async Task<(string? Code, JsonElement Body)> ReadProblemAsync(this HttpResponseMessage response)
    {
        var body = await response.Content.ReadFromJsonAsync<JsonElement>(Options, Ct);
        return (body.TryGetProperty("code", out var code) ? code.GetString() : null, body);
    }
}
