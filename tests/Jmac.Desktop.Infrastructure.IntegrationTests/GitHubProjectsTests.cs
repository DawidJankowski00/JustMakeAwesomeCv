using System.Net;
using System.Text;
using System.Text.Json;
using Jmac.Api.IntegrationTests.Infrastructure;
using Jmac.Desktop.Core.Ai;
using Jmac.Desktop.Core.Profile;
using Jmac.Desktop.Core.Users;
using Jmac.Desktop.Infrastructure.Ai;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Http;
using Microsoft.Extensions.Options;

namespace Jmac.Desktop.Infrastructure.IntegrationTests;

/// <summary>Projects from repositories in the desktop app: the real API with fakes of GitHub, Gemini and Claude Code.</summary>
public sealed class GitHubProjectsTests(ApiFactory factory) : IAsyncLifetime
{
    private readonly FakeRunner _runner = new();
    private readonly string _account = GitHubFake.NewAccount();
    private readonly string _marker = GeminiFake.NewMarker();
    private DesktopApp _app = null!;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private IGitHubProjects GitHub => _app.Services.GetRequiredService<IGitHubProjects>();

    private AiSettings Settings => _app.Services.GetRequiredService<AiSettings>();

    public async ValueTask InitializeAsync()
    {
        _app = await DesktopApp.StartAsync(
            factory, TestTokens.For($"desktop-github-{Guid.NewGuid():N}", "Ada", "ada@example.com"), null, Ct, services => services.AddSingleton<ICliRunner>(_runner));
        var program = Path.Combine(_app.Folder, OperatingSystem.IsWindows() ? "claude.exe" : "claude");
        await File.WriteAllTextAsync(program, "fake", Ct);
        await Settings.SetClaudePathAsync(program, Ct);

        var repository = GitHubFake.Repository(_account, "budget", "Splits bills", "C#", ["docker"]);
        factory.GitHub.Lists(_account, repository);
        factory.GitHub.Has(repository, $"# Budget {_marker}\n\nEvery endpoint has integration tests.", "C#");
    }

    public async ValueTask DisposeAsync()
    {
        await _app.DisposeAsync();
        Directory.Delete(_app.Folder, recursive: true);
    }

    private static object Output() => new
    {
        descriptionPl = "Dzieli rachunki.",
        descriptionEn = "Splits bills.",
        elements = new[] { new { textPl = (string?)null, textEn = "Integration tests", kind = "Quality", evidence = "Every endpoint has integration tests" } },
        technologies = new[] { "Docker", "Kubernetes" },
    };

    private async Task<GitHubRepository> RepositoryAsync() => Assert.Single((await GitHub.ListAsync(_account, Ct)).Repositories);

    [Fact]
    public async Task Lists_fills_in_and_saves_a_project_that_the_list_then_names()
    {
        var repository = await RepositoryAsync();
        Assert.Equal(("budget", $"https://github.com/{_account}/budget", "Splits bills", "C#", 7), (repository.Name, repository.Url, repository.Description, repository.Language, repository.Stars));
        Assert.Null(repository.ProjectId);

        var draft = await GitHub.DraftAsync(repository, Ct);
        Assert.Equal([("C#", RepositorySource.Languages), ("Docker", RepositorySource.Topics)], draft.Technologies.Select(t => (t.Name, t.Source)));
        Assert.Null(draft.Provider);

        var saved = (await _app.Services.GetRequiredService<ProfileEditor>().SaveAsync(GitHubDrafts.Merge(null, draft), null, Ct)).Saved!;
        Assert.Equal("C#, Docker", saved.Field("tech"));
        Assert.Equal(saved.Id, (await RepositoryAsync()).ProjectId);
    }

    [Fact]
    public async Task The_server_describes_by_default()
    {
        factory.Gemini.AnswerProject(_marker, Output());

        var proposal = await GitHub.DescribeAsync(await RepositoryAsync(), onServer: false, Ct);

        Assert.Equal((AiProvider.Server, "Splits bills."), (proposal.Provider, proposal.DescriptionEn));
        var element = Assert.Single(proposal.Elements);
        Assert.Equal((ElementKind.Quality, RepositorySource.Readme, "Every endpoint has integration tests"), (element.Kind, element.Source, element.Evidence));
        Assert.Equal(new ProposalWarning("technology_not_in_repository", "Kubernetes"), Assert.Single(proposal.Warnings));
        Assert.Empty(_runner.Inputs);
    }

    [Fact]
    public async Task Claude_code_describes_when_chosen_and_its_answer_is_checked_by_the_same_rules()
    {
        await Settings.SetProviderAsync(AiProvider.ClaudeCode, Ct);
        _runner.Answers.Enqueue(Envelope(Output()));

        var proposal = await GitHub.DescribeAsync(await RepositoryAsync(), onServer: false, Ct);

        Assert.Equal(AiProvider.ClaudeCode, proposal.Provider);
        Assert.Equal(["Docker"], proposal.Technologies.Select(t => t.Name));
        Assert.Equal("Kubernetes", Assert.Single(proposal.Warnings).Text);
        Assert.StartsWith("<repository>\nname: budget\n", Assert.Single(_runner.Inputs), StringComparison.Ordinal);
        Assert.Contains("--tools", _runner.Arguments);
        Assert.Empty(factory.Gemini.RequestsTo(GeminiFake.ProjectsModel, _marker));
    }

    [Fact]
    public async Task The_server_is_asked_when_the_user_says_so()
    {
        await Settings.SetProviderAsync(AiProvider.ClaudeCode, Ct);
        factory.Gemini.AnswerProject(_marker, Output());

        Assert.Equal(AiProvider.Server, (await GitHub.DescribeAsync(await RepositoryAsync(), onServer: true, Ct)).Provider);
        Assert.Empty(_runner.Inputs);
    }

    [Fact]
    public async Task An_answer_not_in_the_schema_is_tried_once_more_and_then_reported()
    {
        await Settings.SetProviderAsync(AiProvider.ClaudeCode, Ct);
        _runner.Answers.Enqueue(Envelope(null, "Sorry."));
        _runner.Answers.Enqueue(Envelope(null, "Sorry again."));

        var failure = await Assert.ThrowsAsync<LocalAiException>(async () => await GitHub.DescribeAsync(await RepositoryAsync(), onServer: false, Ct));

        Assert.Equal(LocalAiException.InvalidAnswer, failure.Code);
        Assert.Equal(2, _runner.Inputs.Count);
    }

    [Fact]
    public async Task What_github_says_is_its_own_case()
    {
        Assert.Equal("github_account_not_found", (await Assert.ThrowsAsync<GitHubException>(() => GitHub.ListAsync(GitHubFake.NewAccount(), Ct))).Code);
        var repository = await RepositoryAsync();
        Assert.Equal("github_repository_not_found", (await Assert.ThrowsAsync<GitHubException>(() => GitHub.DraftAsync(repository with { Name = "gone" }, Ct))).Code);
        await Assert.ThrowsAsync<GitHubException>(() => GitHub.DescribeAsync(repository with { Name = "gone" }, onServer: true, Ct));
    }

    [Fact]
    public async Task A_limit_is_told_at_once_with_its_time_and_nothing_is_tried_again()
    {
        var requests = 0;
        await using var app = await DesktopApp.StartAsync(factory, TestTokens.For($"desktop-github-{Guid.NewGuid():N}", "Ada", "ada@example.com"), null, Ct, services =>
            services.AddSingleton<IConfigureOptions<HttpClientFactoryOptions>>(new Handlers(request =>
            {
                requests++;
                return new HttpResponseMessage(HttpStatusCode.TooManyRequests)
                {
                    RequestMessage = request,
                    Content = new StringContent("""{"code":"github_rate_limited","availableAt":"2026-11-25T13:30:00+00:00","retryAfter":1800}""", Encoding.UTF8, "application/problem+json"),
                };
            })));

        var limited = await Assert.ThrowsAsync<GitHubException>(() => app.Services.GetRequiredService<IGitHubProjects>().ListAsync("ada", Ct));

        Assert.Equal(("github_rate_limited", new DateTimeOffset(2026, 11, 25, 13, 30, 0, TimeSpan.Zero)), (limited.Code, limited.AvailableAt));
        Assert.Equal(1, requests);
        await app.DisposeAsync();
        Directory.Delete(app.Folder, recursive: true);
    }

    [Fact]
    public async Task A_failing_model_is_the_apis_case()
    {
        factory.Gemini.RejectProject(_marker, 400);
        var repository = await RepositoryAsync();

        await Assert.ThrowsAsync<ApiUnavailableException>(() => GitHub.DescribeAsync(repository, onServer: false, Ct));
    }

    private static string Envelope(object? structured, string result = "") => JsonSerializer.Serialize(new Dictionary<string, object?>
    {
        ["type"] = "result",
        ["is_error"] = false,
        ["result"] = result,
        ["structured_output"] = structured,
        ["modelUsage"] = new Dictionary<string, object> { ["claude-sonnet-test"] = new { } },
    });

    private sealed class FakeRunner : ICliRunner
    {
        public Queue<string> Answers { get; } = new();

        public List<string> Inputs { get; } = [];

        public IReadOnlyList<string> Arguments { get; private set; } = [];

        public Task<CliResult> RunAsync(string program, IReadOnlyList<string> arguments, string? input, string workingDirectory, TimeSpan timeout, CancellationToken cancellationToken)
        {
            Inputs.Add(input ?? string.Empty);
            Arguments = arguments;
            return Task.FromResult(new CliResult(0, Answers.Dequeue(), string.Empty));
        }
    }

    private sealed class Handlers(Func<HttpRequestMessage, HttpResponseMessage> answer) : IConfigureNamedOptions<HttpClientFactoryOptions>
    {
        public void Configure(string? name, HttpClientFactoryOptions options) =>
            options.HttpMessageHandlerBuilderActions.Add(handler => handler.PrimaryHandler = new Answering(answer));

        public void Configure(HttpClientFactoryOptions options) => Configure(Options.DefaultName, options);
    }

    private sealed class Answering(Func<HttpRequestMessage, HttpResponseMessage> answer) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) => Task.FromResult(answer(request));
    }
}
