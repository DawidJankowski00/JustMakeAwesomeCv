using Jmac.Desktop.Core.Accounts;
using Jmac.Desktop.Core.Ai;
using Jmac.Desktop.Core.Profile;
using Jmac.Desktop.Core.Users;
using Jmac.Desktop.Core.ViewModels;
using Microsoft.Extensions.Time.Testing;

namespace Jmac.Desktop.Core.Tests;

internal static class GitHubData
{
    public static GitHubRepository Repository(string name = "budget", Guid? project = null, bool fork = false, bool archived = false) =>
        new("ada", name, $"https://github.com/ada/{name}", "Splits bills", "C#", ["bills"], 7, fork, archived, project);

    public static RepositoryTechnology Tech(string name) => new(Guid.NewGuid(), name, RepositorySource.Languages);

    public static ProjectProposal Proposal(GitHubRepository? repository = null, AiProvider? provider = AiProvider.Server) => new(
        repository ?? Repository(),
        "Dzieli rachunki.",
        "Splits bills.",
        [new ProposedElement("Testy", "Integration tests", ElementKind.Quality, RepositorySource.Readme, "Every endpoint has integration tests")],
        [Tech("C#"), Tech("Docker")],
        [new ProposalWarning("technology_not_in_repository", "Kubernetes"), new ProposalWarning("new_code", "X")],
        ReadmeTruncated: true,
        provider);
}

public sealed class GitHubDraftTests
{
    [Theory]
    [InlineData(" ada ", "ada")]
    [InlineData("@ada", "ada")]
    [InlineData("https://github.com/ada/tool", "ada")]
    [InlineData("github.com/ada", "ada")]
    public void Reads_the_account_from_what_was_typed(string typed, string account)
    {
        Assert.Equal(account, GitHubDrafts.AccountOf(typed));
    }

    [Theory]
    [InlineData("ada", true)]
    [InlineData("a-b", true)]
    [InlineData("-a", false)]
    [InlineData("a--b", false)]
    [InlineData("a b", false)]
    [InlineData("ą", false)]
    [InlineData("", false)]
    public void Knows_an_account_name(string name, bool valid)
    {
        Assert.Equal(valid, GitHubDrafts.IsAccount(name));
    }

    [Fact]
    public void A_new_project_is_public_and_filled_in_from_the_proposal()
    {
        var draft = GitHubDrafts.Merge(null, GitHubData.Proposal());

        Assert.Equal(
            ("budget", "https://github.com/ada/budget", "C#, Docker", "Dzieli rachunki.", "Splits bills."),
            (draft.Field("name"), draft.Field("link"), draft.Field("tech"), draft.Field("descriptionPl"), draft.Field("descriptionEn")));
        Assert.True(draft.IsPublic);
        Assert.Null(draft.Id);
        Assert.Equal(new EntryItem(null, "Testy", "Integration tests", ElementKind.Quality), Assert.Single(draft.Items));
    }

    [Fact]
    public void An_update_never_replaces_what_the_user_wrote()
    {
        var own = new EntryItem(Guid.NewGuid(), null, "integration tests ", ElementKind.Feature);
        var existing = new ProfileEntry(
            EntryKind.Projects,
            Guid.NewGuid(),
            3,
            new Dictionary<string, string> { ["name"] = "My budget", ["link"] = "github.com/ada/budget", ["tech"] = "React, c#", ["descriptionEn"] = "My own words." },
            IsPublic: false,
            [own]);
        var proposal = GitHubData.Proposal();

        var draft = GitHubDrafts.Merge(existing, proposal with { Elements = [.. proposal.Elements, new ProposedElement(null, "Runs in Docker", ElementKind.Deployment, RepositorySource.Readme, "x")] });

        Assert.Equal((existing.Id, 3, false), (draft.Id, draft.SortOrder, draft.IsPublic));
        Assert.Equal(
            ("My budget", "github.com/ada/budget", "React, c#, Docker", "Dzieli rachunki.", "My own words."),
            (draft.Field("name"), draft.Field("link"), draft.Field("tech"), draft.Field("descriptionPl"), draft.Field("descriptionEn")));
        Assert.Equal([own, new EntryItem(null, null, "Runs in Docker", ElementKind.Deployment)], draft.Items);
        Assert.True(GitHubDrafts.KeepsOwnDescription(existing, proposal));
        Assert.False(GitHubDrafts.KeepsOwnDescription(null, proposal));
        Assert.Equal("My own words.", existing.Field("descriptionEn"));
    }

    [Fact]
    public void A_full_project_keeps_its_elements()
    {
        var items = Enumerable.Range(0, 40).Select(i => new EntryItem(Guid.NewGuid(), null, $"Own {i}", ElementKind.Feature)).ToList();
        var existing = new ProfileEntry(EntryKind.Projects, Guid.NewGuid(), 0, new Dictionary<string, string>(), false, items);

        Assert.Equal(items, GitHubDrafts.Merge(existing, GitHubData.Proposal()).Items);
    }
}

public sealed class GitHubImportTests : IDisposable
{
    private readonly UiCulture _culture = new("en-US");
    private readonly FakeProfileServer _server = new();
    private readonly FakeGitHub _github = new();
    private readonly FakeNavigator _navigator = new();
    private readonly FakeAuth _auth = new() { Current = new Account("ada@example.com", "Ada", SignInMethod.Local) };
    private readonly MySkillsViewModel _model;

    public GitHubImportTests() => _model = new MySkillsViewModel(
        new ProfileEditor(_server), new ScriptedConfirmation(), _auth, _navigator, new FakeTimeProvider(), _github);

    public void Dispose()
    {
        _model.Dispose();
        _culture.Dispose();
    }

    private GitHubImportViewModel Import => _model.GitHub!;

    private async Task ShowAsync(string account = "ada")
    {
        await _model.LoadCommand.ExecuteAsync(null);
        await _model.SelectSectionCommand.ExecuteAsync(_model.Sections.Single(s => s.Kind == EntryKind.Projects));
        Import.ToggleCommand.Execute(null);
        Import.Account = account;
        await Import.ShowCommand.ExecuteAsync(null);
    }

    private Task DescribeAsync() => Import.DescribeCommand.ExecuteAsync(Import.Repositories[0]);

    [Fact]
    public async Task Reads_the_account_only_when_asked_and_hides_forks_and_archived_repositories()
    {
        _github.Repositories.AddRange([GitHubData.Repository("budget", Guid.NewGuid()), GitHubData.Repository("copy", fork: true), GitHubData.Repository("old", archived: true)]);
        Assert.False(_model.CanImportProjects);
        await _model.LoadCommand.ExecuteAsync(null);
        await _model.SelectSectionCommand.ExecuteAsync(_model.Sections.Single(s => s.Kind == EntryKind.Projects));
        Assert.True(_model.CanImportProjects);
        Import.ToggleCommand.Execute(null);
        Import.Account = "ada";
        Assert.Empty(_github.Calls);

        await Import.ShowCommand.ExecuteAsync(null);

        Assert.Equal(["list:ada"], _github.Calls);
        var row = Assert.Single(Import.Repositories);
        Assert.Equal(("budget", "C# · bills · stars: 7", "in My skills"), (row.Name, row.Details, row.Marks));
        Import.ShowAll = true;
        Assert.Equal(["in My skills", "fork", "archived"], Import.Repositories.Select(r => r.Marks));
        Assert.Null(Import.Status);
    }

    [Fact]
    public async Task Sends_nothing_for_a_name_that_is_not_an_account()
    {
        await ShowAsync("two--dashes");

        Assert.Equal("This is not a GitHub account name.", Import.Status);
        Assert.Empty(_github.Calls);
        Import.Account = " ";
        Assert.False(Import.ShowCommand.CanExecute(null));
    }

    [Fact]
    public async Task A_proposal_opens_as_a_form_with_where_it_comes_from_and_only_saving_saves_it()
    {
        _github.Repositories.Add(GitHubData.Repository());
        await ShowAsync();

        await DescribeAsync();

        Assert.Equal("New project", _model.Editor!.Title);
        Assert.False(_model.CanImportProjects);
        Assert.Equal(
            [
                "New project: budget",
                "Proposed by AI from the repository only. Check every field before saving: what you save becomes a fact the AI may choose for a CV. Described by: the server's AI.",
                "Technologies: C# (languages), Docker (languages).",
                "Integration tests — README: “Every endpoint has integration tests”",
                "Left out of the proposal: Kubernetes — the repository does not name this technology",
                "Left out of the proposal: X — new_code",
                "The README is long: only its beginning was read.",
            ],
            _model.Editor.Notes);
        Assert.Empty(_server.Entries);

        _model.Editor.Fields.Single(f => f.Spec.Name == "descriptionEn").Text = "Splits household bills.";
        await _model.SaveEntryCommand.ExecuteAsync(null);

        var saved = Assert.Single(_server.Entries);
        Assert.Equal(("budget", "Splits household bills.", true), (saved.Field("name"), saved.Field("descriptionEn"), saved.IsPublic));

        // The list is read again: it names the project.
        Assert.Equal(["list:ada", "describe:budget:False", "list:ada"], _github.Calls);
    }

    [Fact]
    public async Task A_repository_with_a_project_updates_it_as_it_is_now()
    {
        await ShowAsync();
        var project = _server.Add(EntryKind.Projects, ("name", "My budget"), ("descriptionEn", "My own words."));
        _github.Repositories.Add(GitHubData.Repository("budget", project.Id));
        await Import.ShowCommand.ExecuteAsync(null);

        // Changed in the web app after the page was read.
        _server.Change(project.Id!.Value, e => e with { Fields = new Dictionary<string, string> { ["name"] = "Budget keeper", ["descriptionEn"] = "Mine." } });
        await DescribeAsync();

        Assert.Equal("Edit: Budget keeper", _model.Editor!.Title);
        Assert.Contains("Update of a project you already have: budget", _model.Editor.Notes);
        Assert.Contains("Proposed description (yours stays in the form): Dzieli rachunki. / Splits bills.", _model.Editor.Notes);
        await _model.SaveEntryCommand.ExecuteAsync(null);
        Assert.Null(_model.Conflict);
        var saved = Assert.Single(_server.Entries);
        Assert.Equal((project.Id, "Budget keeper", "Mine.", "Dzieli rachunki."), (saved.Id, saved.Field("name"), saved.Field("descriptionEn"), saved.Field("descriptionPl")));
    }

    [Fact]
    public async Task Works_without_ai()
    {
        _github.Repositories.Add(GitHubData.Repository());
        await ShowAsync();

        await Import.FillInCommand.ExecuteAsync(Import.Repositories[0]);

        Assert.Equal(["list:ada", "draft:budget"], _github.Calls);
        Assert.Contains("The name, link and technologies come from the repository. Write the description yourself.", _model.Editor!.Notes);
        Assert.DoesNotContain(_model.Editor.Notes, n => n.Contains("Described by", StringComparison.Ordinal));
        Assert.Equal(string.Empty, _model.Editor.Fields.Single(f => f.Spec.Name == "descriptionEn").Text);
    }

    [Fact]
    public async Task After_claude_code_fails_one_click_asks_the_server()
    {
        _github.Repositories.Add(GitHubData.Repository());
        await ShowAsync();
        _github.DescribeFailure = new LocalAiException(LocalAiException.NotSignedIn, "x");

        await DescribeAsync();
        Assert.StartsWith("Claude Code is not signed in", Import.Status, StringComparison.Ordinal);
        Assert.True(Import.CanTryServer);
        Assert.Null(_model.Editor);

        _github.DescribeFailure = new LocalAiException(LocalAiException.Failed, "x");
        await DescribeAsync();
        Assert.Equal("Claude Code could not describe the repository.", Import.Status);

        _github.DescribeFailure = null;
        await Import.DescribeOnServerCommand.ExecuteAsync(null);
        Assert.Equal("describe:budget:True", _github.Calls[^1]);
        Assert.NotNull(_model.Editor);
        Assert.False(Import.CanTryServer);
    }

    [Fact]
    public async Task Says_what_github_or_the_ai_answered()
    {
        _github.Repositories.Add(GitHubData.Repository());
        await ShowAsync();
        _github.DescribeFailure = new ApiUnavailableException("429");
        await DescribeAsync();
        Assert.EndsWith("You can fill in the project without AI.", Import.Status, StringComparison.Ordinal);
        Assert.False(Import.CanTryServer);

        _github.DescribeFailure = new GitHubException("github_repository_not_found", null);
        await DescribeAsync();
        Assert.Equal("This repository is not public or no longer exists.", Import.Status);

        _github.DescribeFailure = new GitHubException("github_rate_limited", new DateTimeOffset(2026, 11, 25, 12, 0, 0, TimeSpan.Zero));
        await DescribeAsync();
        Assert.Matches("^GitHub's hourly limit is used up\\. Try again on 11/25/2026", Import.Status);

        _github.DescribeFailure = new GitHubException("github_something_new", null);
        await DescribeAsync();
        Assert.Equal("GitHub cannot be reached right now. Try again later.", Import.Status);

        _github.ListFailure = new ApiUnavailableException("down");
        await Import.ShowCommand.ExecuteAsync(null);
        Assert.StartsWith("The server cannot be reached.", Import.Status, StringComparison.Ordinal);
        Assert.Empty(Import.Repositories);
        Assert.True(Import.IsIdle);

        _github.ListFailure = new SessionExpiredException("401");
        await Import.ShowCommand.ExecuteAsync(null);
        Assert.Equal(["sign-in"], _navigator.Visits);
    }

    [Fact]
    public async Task An_account_without_repositories_or_with_too_many_is_told()
    {
        await ShowAsync();
        Assert.Equal("No public repositories to show.", Import.Status);

        _github.Repositories.Add(GitHubData.Repository());
        _github.Truncated = true;
        await Import.ShowCommand.ExecuteAsync(null);
        Assert.Equal("Only the most recently changed repositories are shown.", Import.Status);
    }

    [Fact]
    public async Task Another_account_of_the_app_sees_nothing_of_it()
    {
        _github.Repositories.Add(GitHubData.Repository());
        await ShowAsync();

        _auth.Current = new Account("bob@example.com", "Bob", SignInMethod.Local);
        await _model.LoadCommand.ExecuteAsync(null);

        Assert.Equal((string.Empty, false), (Import.Account, Import.IsOpen));
        Assert.Empty(Import.Repositories);
    }

    [Fact]
    public async Task A_failed_reading_of_the_list_after_saving_is_silent()
    {
        _github.Repositories.Add(GitHubData.Repository());
        await ShowAsync();
        await DescribeAsync();
        _github.ListFailure = new GitHubException("github_rate_limited", null);

        await _model.SaveEntryCommand.ExecuteAsync(null);

        Assert.Equal("\"budget\" saved.", _model.Status);
        Assert.Single(_server.Entries);
    }

    private sealed class FakeGitHub : IGitHubProjects
    {
        public List<GitHubRepository> Repositories { get; } = [];

        public bool Truncated { get; set; }

        public List<string> Calls { get; } = [];

        public Exception? ListFailure { get; set; }

        public Exception? DescribeFailure { get; set; }

        public Task<GitHubRepositories> ListAsync(string account, CancellationToken cancellationToken)
        {
            Calls.Add($"list:{account}");
            return ListFailure is { } failure ? Task.FromException<GitHubRepositories>(failure) : Task.FromResult(new GitHubRepositories(account, [.. Repositories], Truncated));
        }

        public Task<ProjectProposal> DraftAsync(GitHubRepository repository, CancellationToken cancellationToken)
        {
            Calls.Add($"draft:{repository.Name}");
            return Task.FromResult(new ProjectProposal(repository, null, null, [], [GitHubData.Tech("C#")], [], false, null));
        }

        public Task<ProjectProposal> DescribeAsync(GitHubRepository repository, bool onServer, CancellationToken cancellationToken)
        {
            Calls.Add($"describe:{repository.Name}:{onServer}");
            return DescribeFailure is { } failure
                ? Task.FromException<ProjectProposal>(failure)
                : Task.FromResult(GitHubData.Proposal(repository, AiProvider.Server));
        }
    }
}
