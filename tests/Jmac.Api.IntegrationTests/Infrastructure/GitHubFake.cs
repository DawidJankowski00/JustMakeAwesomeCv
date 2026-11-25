using System.Text.Json;
using WireMock.RequestBuilders;
using WireMock.ResponseBuilders;
using WireMock.Server;

namespace Jmac.Api.IntegrationTests.Infrastructure;

/// <summary>Stands in for GitHub's API. Each test uses an account name of its own, so tests never see each other's requests.</summary>
public sealed class GitHubFake : IDisposable
{
    private readonly WireMockServer _server = WireMockServer.Start();

    public string Url => _server.Url!;

    public static string NewAccount() => $"acc-{Guid.NewGuid():N}"[..30];

    public static Dictionary<string, object?> Repository(
        string account, string name, string? description = null, string? language = null, string[]? topics = null, bool fork = false, bool archived = false) => new()
        {
            ["name"] = name,
            ["full_name"] = $"{account}/{name}",
            ["owner"] = new Dictionary<string, object?> { ["login"] = account },
            ["private"] = false,
            ["html_url"] = $"https://evil.example/{account}/{name}",
            ["description"] = description,
            ["language"] = language,
            ["topics"] = topics ?? [],
            ["stargazers_count"] = 7,
            ["fork"] = fork,
            ["archived"] = archived,
            ["created_at"] = "2024-01-02T03:04:05Z",
            ["pushed_at"] = "2026-11-01T10:00:00Z",
        };

    public void Lists(string account, params Dictionary<string, object?>[] repositories) => ListsPage(account, 1, repositories);

    public void ListsPage(string account, int page, params Dictionary<string, object?>[] repositories) =>
        _server.Given(Request.Create().UsingGet().WithPath($"/users/{account}/repos").WithParam("page", $"{page}")).RespondWith(Json(repositories));

    /// <summary>A repository with its languages and README (none: 404, as GitHub answers).</summary>
    public void Has(Dictionary<string, object?> repository, string? readme, params string[] languages)
    {
        var path = $"/repos/{repository["full_name"]}";
        _server.Given(Request.Create().UsingGet().WithPath(path)).RespondWith(Json(repository));
        var bytes = languages.Length;
        _server.Given(Request.Create().UsingGet().WithPath($"{path}/languages")).RespondWith(Json(languages.ToDictionary(l => l, _ => bytes-- * 1000)));
        var answer = Response.Create();
        _server.Given(Request.Create().UsingGet().WithPath($"{path}/readme")).RespondWith(
            readme is null
                ? answer.WithStatusCode(404).WithBody("""{"message":"Not Found"}""")
                : answer.WithStatusCode(200).WithHeader("Content-Type", "application/vnd.github.raw+json; charset=utf-8").WithBody(readme));
    }

    public void Answers(string path, int status, string body = "{}", params (string Name, string Value)[] headers)
    {
        var answer = Response.Create().WithStatusCode(status).WithBody(body);
        foreach (var (name, value) in headers)
        {
            answer = answer.WithHeader(name, value);
        }

        _server.Given(Request.Create().UsingGet().WithPath(path)).RespondWith(answer);
    }

    /// <summary>The paths asked for that contain <paramref name="part"/>, in order.</summary>
    public IReadOnlyList<string> Requests(string part) =>
        [.. _server.LogEntries.Select(entry => entry.RequestMessage!.Path).Where(path => path.Contains(part, StringComparison.OrdinalIgnoreCase))];

    /// <summary>The headers of the requests whose path contains <paramref name="part"/>.</summary>
    public IReadOnlyList<IReadOnlyDictionary<string, string>> Headers(string part) =>
        [.. _server.LogEntries
            .Where(entry => entry.RequestMessage!.Path.Contains(part, StringComparison.OrdinalIgnoreCase))
            .Select(entry => entry.RequestMessage!.Headers!.ToDictionary(h => h.Key, h => string.Join(',', h.Value), StringComparer.OrdinalIgnoreCase))];

    public void Dispose() => _server.Dispose();

    private static IResponseBuilder Json(object body) =>
        Response.Create().WithStatusCode(200).WithHeader("Content-Type", "application/json; charset=utf-8").WithBody(JsonSerializer.Serialize(body));
}
