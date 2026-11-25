using System.Net;
using Jmac.Api.IntegrationTests.Infrastructure;
using Jmac.Modules.Ai.GitHub;
using Jmac.SharedKernel.Results;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Hosting.Internal;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;

namespace Jmac.Api.IntegrationTests;

/// <summary>Reading GitHub: the one address, the limits, the sizes and the cache, against a local fake.</summary>
public sealed class GitHubClientTests : IDisposable
{
    private readonly GitHubFake _github = new();
    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 11, 25, 12, 0, 0, TimeSpan.Zero));
    private readonly GitHubClient _client;
    private readonly string _account = GitHubFake.NewAccount();

    public GitHubClientTests() => _client = Client(_github.Url);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public void Dispose()
    {
        _client.Dispose();
        _github.Dispose();
    }

    private GitHubClient Client(string address) =>
        new(Options.Create(new GitHubOptions { TestAddress = address }), Environment("Testing"), _time, NullLogger<GitHubClient>.Instance);

    private static HostingEnvironment Environment(string name) => new() { EnvironmentName = name };

    [Theory]
    [InlineData("Local")]
    [InlineData("Production")]
    [InlineData("Development")]
    public void The_address_is_always_githubs_outside_the_tests(string environment)
    {
        Assert.Equal(new Uri("https://api.github.com/"), GitHubClient.AddressFor(new GitHubOptions { TestAddress = "http://evil.example/" }, Environment(environment)));
    }

    [Theory]
    [InlineData("https://api.github.com/users/a", true)]
    [InlineData("http://api.github.com/users/a", false)]
    [InlineData("http://api.github.com:443/users/a", false)]
    [InlineData("https://api.github.com:8443/users/a", false)]
    [InlineData("https://api.github.com.evil.example/users/a", false)]
    [InlineData("https://raw.githubusercontent.com/a/b", false)]
    [InlineData("https://user@api.github.com/users/a", false)]
    [InlineData("http://127.0.0.1:47820/api/v1/me", false)]
    public async Task No_other_host_can_be_reached(string address, bool allowed)
    {
        using var handler = new GitHubClient.OnlyAddressHandler(GitHubClient.Address) { InnerHandler = new Answering() };
        using var http = new HttpClient(handler);

        if (allowed)
        {
            Assert.Equal(HttpStatusCode.OK, (await http.GetAsync(new Uri(address), Ct)).StatusCode);
        }
        else
        {
            await Assert.ThrowsAsync<HttpRequestException>(() => http.GetAsync(new Uri(address), Ct));
        }
    }

    [Fact]
    public async Task A_redirect_is_never_followed()
    {
        using var elsewhere = new GitHubFake();
        elsewhere.Answers("/stolen", 200, "[]");
        foreach (var status in new[] { 301, 302, 307, 308 })
        {
            var account = GitHubFake.NewAccount();
            _github.Answers($"/users/{account}/repos", status, "{}", ("Location", $"{elsewhere.Url}/stolen"));

            Assert.Equal("github_account_not_found", (await _client.ListAsync(account, Ct)).Error!.Code);
        }

        Assert.Empty(elsewhere.Requests("stolen"));
    }

    [Theory]
    [InlineData("")]
    [InlineData("-dash")]
    [InlineData("dash-")]
    [InlineData("two--dashes")]
    [InlineData("under_score")]
    [InlineData("a/b")]
    [InlineData("a b")]
    [InlineData("..")]
    [InlineData("a%2fb")]
    [InlineData("a?x=1")]
    [InlineData("a#b")]
    [InlineData("a\n")]
    [InlineData("zażółć")]
    [InlineData("aaaaaaaaaabbbbbbbbbbccccccccccdddddddddd")]
    public async Task A_name_that_is_not_an_account_is_never_sent(string account)
    {
        Assert.Equal("github_account_invalid", (await _client.ListAsync(account, Ct)).Error!.Code);
        Assert.Equal("github_account_invalid", (await _client.GetAsync(account, "repo", Ct)).Error!.Code);
        Assert.Empty(_github.Requests("/"));
    }

    [Theory]
    [InlineData("..")]
    [InlineData(".")]
    [InlineData("a/b")]
    [InlineData("a b")]
    [InlineData("a?b")]
    [InlineData("")]
    public async Task A_name_that_is_not_a_repository_is_never_sent(string name)
    {
        Assert.Equal("github_repository_not_found", (await _client.GetAsync(_account, name, Ct)).Error!.Code);
        Assert.Empty(_github.Requests("/"));
    }

    [Theory]
    [InlineData("https://github.com/Ada/Tool", "ada/tool")]
    [InlineData("github.com/ada/tool/", "ada/tool")]
    [InlineData("http://www.github.com/ada/tool.git", "ada/tool")]
    [InlineData("https://github.com/ada/tool?tab=readme#top", "ada/tool")]
    [InlineData("https://github.com/ada/my.tool", "ada/my.tool")]
    [InlineData("https://github.com/ada", null)]
    [InlineData("https://github.com/ada/tool/issues", null)]
    [InlineData("https://gitlab.com/ada/tool", null)]
    [InlineData("https://evilgithub.com/ada/tool", null)]
    [InlineData("https://github.com.evil.example/ada/tool", null)]
    [InlineData(null, null)]
    public void Recognises_the_repository_of_a_link(string? link, string? repository)
    {
        Assert.Equal(repository, GitHubNames.FromLink(link));
    }

    [Fact]
    public async Task Lists_the_public_repositories_and_takes_nothing_else_from_the_answer()
    {
        var secret = GitHubFake.Repository(_account, "secret");
        secret["private"] = true;
        var foreign = GitHubFake.Repository(_account, "../../user");
        var nobody = GitHubFake.Repository(_account, "nobody");
        nobody["owner"] = null;
        _github.Lists(
            _account,
            GitHubFake.Repository(_account, "tool", "Line one\nline two\u0007", "C#", ["dotnet", "cli"]),
            GitHubFake.Repository(_account, "copy", fork: true, archived: true),
            secret,
            foreign,
            nobody);

        var list = (await _client.ListAsync(_account, Ct)).Value;

        Assert.Equal(["tool", "copy"], list.Repositories.Select(r => r.Name));
        var tool = list.Repositories[0];
        Assert.Equal(($"https://github.com/{_account}/tool", "Line one line two", "C#", 7), (tool.Url, tool.Description, tool.Language, tool.Stars));
        Assert.Equal(["dotnet", "cli"], tool.Topics);
        Assert.Equal((true, true), (list.Repositories[1].IsFork, list.Repositories[1].IsArchived));
        Assert.False(list.Truncated);

        // Nothing personal goes out: a fixed client name, no token, no cookie.
        var headers = Assert.Single(_github.Headers(_account));
        Assert.Equal("JustMakeAwsomeCv", headers["User-Agent"]);
        Assert.DoesNotContain("Authorization", headers.Keys);
        Assert.DoesNotContain("Cookie", headers.Keys);
    }

    [Fact]
    public async Task Reads_at_most_the_first_pages()
    {
        for (var page = 1; page <= 4; page++)
        {
            var number = page;
            _github.ListsPage(_account, page, [.. Enumerable.Range(0, GitHubClient.PageSize).Select(i => GitHubFake.Repository(_account, $"r{number}-{i}"))]);
        }

        var list = (await _client.ListAsync(_account, Ct)).Value;

        Assert.Equal(GitHubClient.PageSize * GitHubClient.MaxPages, list.Repositories.Count);
        Assert.True(list.Truncated);
        Assert.Equal(GitHubClient.MaxPages, _github.Requests(_account).Count);
    }

    [Fact]
    public async Task Keeps_the_answers_for_a_short_time()
    {
        _github.Lists(_account, GitHubFake.Repository(_account, "tool"));
        _github.Has(GitHubFake.Repository(_account, "tool"), "# Tool", "C#", "HTML");

        await _client.ListAsync(_account, Ct);
        await _client.ListAsync(_account.ToUpperInvariant(), Ct);
        var first = (await _client.GetAsync(_account, "tool", Ct)).Value;
        var second = (await _client.GetAsync(_account, "TOOL", Ct)).Value;

        Assert.Same(first, second);
        Assert.Equal(["C#", "HTML"], first.Languages);

        // The listed repository is not read again: only its languages and README.
        Assert.Equal([$"/users/{_account}/repos", $"/repos/{_account}/tool/languages", $"/repos/{_account}/tool/readme"], _github.Requests(_account));

        _time.Advance(GitHubClient.CacheTime);
        await _client.GetAsync(_account, "tool", Ct);
        Assert.Equal(6, _github.Requests(_account).Count);
    }

    [Fact]
    public async Task A_repository_without_a_readme_is_read_and_a_huge_one_is_cut()
    {
        _github.Has(GitHubFake.Repository(_account, "bare"), null, "C#");
        _github.Has(GitHubFake.Repository(_account, "huge"), $"# Huge\n{new string('x', 2_000_000)}");

        _github.Has(GitHubFake.Repository(_account, "long"), new string('y', GitHubClient.MaxReadmeLength + 1));

        var bare = (await _client.GetAsync(_account, "bare", Ct)).Value;
        var lengthy = (await _client.GetAsync(_account, "long", Ct)).Value;
        var huge = (await _client.GetAsync(_account, "huge", Ct)).Value;

        Assert.Equal((null, false), (bare.Readme, bare.ReadmeTruncated));
        Assert.Equal((GitHubClient.MaxReadmeLength, true), (huge.Readme!.Length, huge.ReadmeTruncated));
        Assert.Equal((GitHubClient.MaxReadmeLength, true), (lengthy.Readme!.Length, lengthy.ReadmeTruncated));
    }

    [Fact]
    public async Task An_answer_that_is_too_large_or_not_json_is_refused()
    {
        var large = GitHubFake.NewAccount();
        _github.Answers($"/users/{large}/repos", 200, $"[]{new string(' ', GitHubClient.MaxAnswerBytes + 1)}");
        var broken = GitHubFake.NewAccount();
        _github.Answers($"/users/{broken}/repos", 200, "<html>");
        var wrong = GitHubFake.NewAccount();
        _github.Answers($"/users/{wrong}/repos", 200, """{"message":"x"}""");

        foreach (var account in new[] { large, broken, wrong })
        {
            Assert.Equal("github_unavailable", (await _client.ListAsync(account, Ct)).Error!.Code);
        }
    }

    [Fact]
    public async Task Says_what_is_missing_and_when_github_fails()
    {
        _github.Answers($"/users/{_account}/repos", 404);
        Assert.Equal("github_account_not_found", (await _client.ListAsync(_account, Ct)).Error!.Code);
        Assert.Equal("github_repository_not_found", (await _client.GetAsync(_account, "nothing", Ct)).Error!.Code);

        var failing = GitHubFake.NewAccount();
        _github.Answers($"/users/{failing}/repos", 502);
        Assert.Equal("github_unavailable", (await _client.ListAsync(failing, Ct)).Error!.Code);
        Assert.Single(_github.Requests(failing));

        // A refusal that is not the limit does not stop the next request.
        var forbidden = GitHubFake.NewAccount();
        _github.Answers($"/users/{forbidden}/repos", 403, "{}", ("x-ratelimit-remaining", "12"));
        Assert.Equal("github_unavailable", (await _client.ListAsync(forbidden, Ct)).Error!.Code);
        Assert.Equal("github_account_not_found", (await _client.ListAsync(_account, Ct)).Error!.Code);

        using var nobody = Client("http://127.0.0.1:1/");
        Assert.Equal("github_unavailable", (await nobody.ListAsync(_account, Ct)).Error!.Code);
    }

    [Theory]
    [InlineData(403)]
    [InlineData(429)]
    public async Task At_the_hourly_limit_nothing_is_sent_until_it_resets(int status)
    {
        var reset = _time.GetUtcNow().AddMinutes(20);
        _github.Answers($"/users/{_account}/repos", status, "{}", ("x-ratelimit-remaining", "0"), ("x-ratelimit-reset", $"{reset.ToUnixTimeSeconds()}"));

        var limited = (await _client.ListAsync(_account, Ct)).Error!;

        Assert.Equal(("github_rate_limited", ErrorType.TooManyRequests), (limited.Code, limited.Type));
        Assert.Equal(reset, limited.Details!["availableAt"]);
        Assert.Equal(1200, limited.Details[Error.RetryAfterDetail]);

        var other = GitHubFake.NewAccount();
        _github.Lists(other, GitHubFake.Repository(other, "tool"));
        Assert.Equal("github_rate_limited", (await _client.ListAsync(other, Ct)).Error!.Code);
        Assert.Empty(_github.Requests(other));

        _time.Advance(TimeSpan.FromMinutes(20));
        Assert.True((await _client.ListAsync(other, Ct)).IsSuccess);
    }

    [Fact]
    public async Task A_wait_is_never_longer_than_githubs_window()
    {
        _github.Answers($"/users/{_account}/repos", 429, "{}", ("Retry-After", "999999"));

        var limited = (await _client.ListAsync(_account, Ct)).Error!;

        Assert.Equal(_time.GetUtcNow().AddHours(1), limited.Details!["availableAt"]);
    }

    private sealed class Answering : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK));
    }
}
