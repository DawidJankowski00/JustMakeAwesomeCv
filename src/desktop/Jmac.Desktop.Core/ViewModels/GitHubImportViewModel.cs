using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Jmac.Desktop.Core.Accounts;
using Jmac.Desktop.Core.Ai;
using Jmac.Desktop.Core.Platform;
using Jmac.Desktop.Core.Profile;
using Jmac.Desktop.Core.Resources;
using Jmac.Desktop.Core.Users;

namespace Jmac.Desktop.Core.ViewModels;

/// <summary>A repository as the list shows it.</summary>
public sealed record RepositoryRow(GitHubRepository Repository, string Details, string? Marks)
{
    public string Name => Repository.Name;

    public string? Description => Repository.Description;

    public string DescribeName => Texts.Format("github.describeNamed", Name);

    public string PlainName => Texts.Format("github.plainNamed", Name);
}

/// <summary>
/// Projects from a GitHub account: its public repositories, read only when the user asks, and for a chosen one a proposed
/// project (by the AI of the settings, the server's AI or without AI) that opens as a form. Nothing is saved here.
/// </summary>
public sealed partial class GitHubImportViewModel(IGitHubProjects github, IAuthService auth, INavigator navigator) : ObservableObject
{
    private IReadOnlyList<GitHubRepository> _all = [];
    private string? _account;

    /// <summary>Opens the form of a proposal (set by the page).</summary>
    public Func<ProjectProposal, Task>? Open { get; set; }

    [ObservableProperty]
    public partial bool IsOpen { get; set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ShowCommand))]
    public partial string Account { get; set; } = string.Empty;

    [ObservableProperty]
    public partial IReadOnlyList<RepositoryRow> Repositories { get; set; } = [];

    [ObservableProperty]
    public partial bool HasRepositories { get; set; }

    /// <summary>Forks and archived repositories too.</summary>
    [ObservableProperty]
    public partial bool ShowAll { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsIdle))]
    [NotifyCanExecuteChangedFor(nameof(ShowCommand), nameof(DescribeCommand), nameof(DescribeOnServerCommand), nameof(FillInCommand))]
    public partial bool IsBusy { get; set; }

    public bool IsIdle => !IsBusy;

    [ObservableProperty]
    public partial string? Status { get; set; }

    /// <summary>The repository Claude Code failed on: one click tries the server.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanTryServer))]
    public partial RepositoryRow? Failed { get; set; }

    public bool CanTryServer => Failed is not null;

    [RelayCommand]
    private void Toggle() => IsOpen = !IsOpen;

    [RelayCommand(CanExecute = nameof(CanShow))]
    private async Task ShowAsync(CancellationToken cancellationToken)
    {
        var account = GitHubDrafts.AccountOf(Account);
        Failed = null;
        Display([]);
        _account = null;
        if (!GitHubDrafts.IsAccount(account))
        {
            Status = Texts.Get("github.error.github_account_invalid");
            return;
        }

        Status = null;
        await RunAsync(async () =>
        {
            var list = await github.ListAsync(account, cancellationToken);
            _account = account;
            Display(list.Repositories);
            Status = (list.Truncated, Repositories.Count) switch
            {
                (_, 0) => Texts.Get("github.empty"),
                (true, _) => Texts.Get("github.truncated"),
                _ => null,
            };
        });
    }

    private bool CanShow() => IsIdle && !string.IsNullOrWhiteSpace(Account);

    [RelayCommand(CanExecute = nameof(IsIdle))]
    private Task DescribeAsync(RepositoryRow? row, CancellationToken cancellationToken) => DescribeWithAsync(row, onServer: false, cancellationToken);

    /// <summary>After Claude Code failed: the server's AI.</summary>
    [RelayCommand(CanExecute = nameof(IsIdle))]
    private Task DescribeOnServerAsync(CancellationToken cancellationToken) => DescribeWithAsync(Failed, onServer: true, cancellationToken);

    [RelayCommand(CanExecute = nameof(IsIdle))]
    private async Task FillInAsync(RepositoryRow? row, CancellationToken cancellationToken)
    {
        if (row is null)
        {
            return;
        }

        Failed = null;
        Status = null;
        await RunAsync(async () => await OpenAsync(await github.DraftAsync(row.Repository, cancellationToken)));
    }

    /// <summary>Reads the list again after a project was saved (from the API's short cache): it names the project then.</summary>
    public async Task RefreshAsync(CancellationToken cancellationToken)
    {
        if (_account is not { } account)
        {
            return;
        }

        try
        {
            Display((await github.ListAsync(account, cancellationToken)).Repositories);
        }
        catch (Exception failure) when (failure is GitHubException or ApiUnavailableException or ApiRejectedException or SessionExpiredException)
        {
            // Only the marks of the list: the next action says what is wrong.
        }
    }

    /// <summary>Forgets everything (another account of the app).</summary>
    public void Clear()
    {
        _account = null;
        Account = string.Empty;
        Failed = null;
        Status = null;
        IsOpen = false;
        Display([]);
    }

    partial void OnShowAllChanged(bool value) => Display(_all);

    private async Task DescribeWithAsync(RepositoryRow? row, bool onServer, CancellationToken cancellationToken)
    {
        if (row is null)
        {
            return;
        }

        Failed = null;
        Status = Texts.Get("github.describing");
        await RunAsync(async () =>
        {
            try
            {
                await OpenAsync(await github.DescribeAsync(row.Repository, onServer, cancellationToken));
                Status = null;
            }
            catch (LocalAiException failure)
            {
                Failed = row;
                Status = Texts.Get(failure.Code == LocalAiException.Failed ? "github.localFailed" : $"fill.local.{failure.Code}");
            }
            catch (ApiUnavailableException)
            {
                Status = $"{Texts.Get("fill.unavailable")} {Texts.Get("github.withoutAi")}";
            }
            catch (ApiRejectedException)
            {
                Status = $"{Texts.Get("fill.refused")} {Texts.Get("github.withoutAi")}";
            }
        });
    }

    private Task OpenAsync(ProjectProposal proposal) => Open?.Invoke(proposal) ?? Task.CompletedTask;

    private void Display(IReadOnlyList<GitHubRepository> repositories)
    {
        _all = repositories;
        Repositories =
        [
            .. repositories
                .Where(repository => ShowAll || (!repository.IsFork && !repository.IsArchived))
                .Select(repository => new RepositoryRow(
                    repository,
                    Join(" · ", repository.Language, string.Join(", ", repository.Topics), repository.Stars > 0 ? Texts.Format("github.stars", repository.Stars) : null) ?? string.Empty,
                    Join(
                        ", ",
                        repository.ProjectId is null ? null : Texts.Get("github.inProfile"),
                        repository.IsFork ? Texts.Get("github.fork") : null,
                        repository.IsArchived ? Texts.Get("github.archived") : null))),
        ];
        HasRepositories = repositories.Count > 0;
    }

    private static string? Join(string separator, params string?[] parts)
    {
        var text = string.Join(separator, parts.Where(part => !string.IsNullOrEmpty(part)));
        return text.Length == 0 ? null : text;
    }

    private async Task RunAsync(Func<Task> call)
    {
        IsBusy = true;
        try
        {
            await call();
        }
        catch (GitHubException refused)
        {
            Status = refused is { Code: "github_rate_limited", AvailableAt: { } at }
                ? Texts.Format("github.error.github_rate_limited", at.ToLocalTime().ToString("g", CultureInfo.CurrentCulture))
                : Known(refused.Code);
        }
        catch (Exception failure) when (failure is ApiUnavailableException or ApiRejectedException)
        {
            Status = Texts.Get("mySkills.unavailable");
        }
        catch (SessionExpiredException)
        {
            await auth.SignOutAsync(CancellationToken.None);
            await navigator.ShowSignInAsync();
        }
        finally
        {
            IsBusy = false;
        }
    }

    private static string Known(string code)
    {
        var key = $"github.error.{code}";
        var text = Texts.Get(key);
        return text == key ? Texts.Get("github.error.github_unavailable") : text;
    }
}
