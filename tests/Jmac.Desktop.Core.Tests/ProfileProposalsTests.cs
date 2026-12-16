using Jmac.Desktop.Core.Accounts;
using Jmac.Desktop.Core.Local;
using Jmac.Desktop.Core.Profile;
using Jmac.Desktop.Core.Settings;
using Jmac.Desktop.Core.ViewModels;
using Microsoft.Extensions.Time.Testing;

namespace Jmac.Desktop.Core.Tests;

internal sealed class InMemoryProposalsClient : IProfileProposalsClient
{
    public bool AutoSaveNew { get; set; }

    public string? GitHubAccount { get; set; }

    public List<ProfileProposalItem> Pending { get; } = [];

    public List<ProfileProposalItem> AutoSaved { get; } = [];

    public List<Guid> ApprovedIds { get; } = [];

    public List<Guid> MergedIds { get; } = [];

    public List<Guid> DroppedIds { get; } = [];

    public ApproveProposalInput? LastEdit { get; private set; }

    public Task<ProposalsInbox> GetInboxAsync(CancellationToken cancellationToken = default) =>
        Task.FromResult(new ProposalsInbox([.. Pending], [.. AutoSaved], [], new ProposalSettingsModel(AutoSaveNew, GitHubAccount)));

    public Task<ProposalSettingsModel> GetSettingsAsync(CancellationToken cancellationToken = default) =>
        Task.FromResult(new ProposalSettingsModel(AutoSaveNew, GitHubAccount));

    public Task<ProposalSettingsModel> UpdateSettingsAsync(bool autoSaveNew, string? gitHubAccount = null, CancellationToken cancellationToken = default)
    {
        AutoSaveNew = autoSaveNew;
        GitHubAccount = gitHubAccount;
        return Task.FromResult(new ProposalSettingsModel(AutoSaveNew, GitHubAccount));
    }

    public Task<ProposeFromGitHubResult> ProposeFromGitHubAsync(
        string account, IReadOnlyList<string>? repositories = null, bool useAi = true, CancellationToken cancellationToken = default) =>
        throw new NotSupportedException();

    public Task<ProfileProposalItem> ApproveAsync(Guid id, ApproveProposalInput? edit = null, CancellationToken cancellationToken = default)
    {
        var item = Pending.Single(p => p.Id == id);
        Pending.Remove(item);
        ApprovedIds.Add(id);
        LastEdit = edit;
        return Task.FromResult(item with { Status = ProposalStatus.Approved });
    }

    public Task<ProfileProposalItem> MergeAsync(Guid id, CancellationToken cancellationToken = default)
    {
        var item = Pending.Single(p => p.Id == id);
        Pending.Remove(item);
        MergedIds.Add(id);
        return Task.FromResult(item with { Status = ProposalStatus.Merged });
    }

    public Task<ProfileProposalItem> DropAsync(Guid id, CancellationToken cancellationToken = default)
    {
        var item = Pending.Single(p => p.Id == id);
        Pending.Remove(item);
        DroppedIds.Add(id);
        return Task.FromResult(item with { Status = ProposalStatus.Dropped });
    }

    public Task<ApproveAllNewResult> ApproveAllNewAsync(CancellationToken cancellationToken = default)
    {
        var news = Pending.Where(p => p.Match == ProposalMatch.New).ToList();
        foreach (var item in news)
        {
            Pending.Remove(item);
            ApprovedIds.Add(item.Id);
        }

        return Task.FromResult(new ApproveAllNewResult(news.Count, 0));
    }
}

public sealed class ProfileProposalsTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task MySkillsViewModel_loads_proposals_tab_and_runs_approve_edit_merge_drop_and_approve_all()
    {
        var proposals = new InMemoryProposalsClient();
        var newSkill = new ProfileProposalItem(
            Guid.NewGuid(), ProposalKind.Skill, ProposalStatus.Pending, ProposalMatch.New,
            null, null, null, "github", "octo/app", "https://github.com/octo/app",
            "Docker", "Found in GitHub: octo/app (Topics)",
            new SkillProposalData(Guid.NewGuid(), "Docker", null, null), null, [], DateTimeOffset.UtcNow, null);
        var dupProject = new ProfileProposalItem(
            Guid.NewGuid(), ProposalKind.Project, ProposalStatus.Pending, ProposalMatch.Duplicate,
            Guid.NewGuid(), "Existing App", null, "github", "octo/app", "https://github.com/octo/app",
            "app", "GitHub repository octo/app",
            null, new ProjectProposalData("app", "https://github.com/octo/app", null, "Repo desc", "C#, Docker", true, []), [], DateTimeOffset.UtcNow, null);
        var dropSkill = new ProfileProposalItem(
            Guid.NewGuid(), ProposalKind.Skill, ProposalStatus.Pending, ProposalMatch.New,
            null, null, null, "github", "octo/app", "https://github.com/octo/app",
            "Redis", "Found in GitHub: octo/app (Topics)",
            new SkillProposalData(Guid.NewGuid(), "Redis", null, null), null, [], DateTimeOffset.UtcNow, null);
        var autoSaved = new ProfileProposalItem(
            Guid.NewGuid(), ProposalKind.Skill, ProposalStatus.AutoSaved, ProposalMatch.New,
            null, null, Guid.NewGuid(), "github", "octo/other", "https://github.com/octo/other",
            "Go", "Found in GitHub: octo/other (Languages)",
            new SkillProposalData(Guid.NewGuid(), "Go", null, null), null, [], DateTimeOffset.UtcNow, DateTimeOffset.UtcNow);

        proposals.Pending.AddRange([newSkill, dupProject, dropSkill]);
        proposals.AutoSaved.Add(autoSaved);

        var profileClient = new FakeProfileServer();
        var auth = new FakeAuth { Current = new Account("a@example.com", "Ada", SignInMethod.Local) };
        using var vm = new MySkillsViewModel(
            new ProfileEditor(profileClient),
            new ScriptedConfirmation(),
            auth,
            new FakeNavigator(),
            new FakeTimeProvider(DateTimeOffset.UtcNow),
            github: null,
            proposals: proposals);

        await vm.LoadCommand.ExecuteAsync(Ct);

        var proposalsTab = Assert.Single(vm.Sections, s => s.IsProposals);
        Assert.Equal(3, proposalsTab.Count);

        await vm.SelectSectionCommand.ExecuteAsync(proposalsTab);
        Assert.True(vm.IsProposals);
        Assert.NotNull(vm.Proposals);
        Assert.Equal(3, vm.Proposals.Pending.Count);
        Assert.Single(vm.Proposals.AutoSaved);
        Assert.True(vm.Proposals.CanApproveAllNew);

        // Edit & approve Docker skill.
        var dockerRow = Assert.Single(vm.Proposals.Pending, r => r.Title == "Docker");
        vm.Proposals.EditCommand.Execute(dockerRow);
        Assert.NotNull(vm.Proposals.Editing);
        vm.Proposals.Editing.Note = "Containers";
        await vm.Proposals.SaveEditAndApproveCommand.ExecuteAsync(Ct);
        Assert.Contains(newSkill.Id, proposals.ApprovedIds);
        Assert.Equal("Containers", proposals.LastEdit?.Skill?.Note);

        // Merge Duplicate project.
        var dupRow = Assert.Single(vm.Proposals.Pending, r => r.Title == "app");
        Assert.True(dupRow.CanMerge);
        await vm.Proposals.MergeCommand.ExecuteAsync(dupRow);
        Assert.Contains(dupProject.Id, proposals.MergedIds);

        // Drop Redis skill.
        var dropRow = Assert.Single(vm.Proposals.Pending, r => r.Title == "Redis");
        await vm.Proposals.DropCommand.ExecuteAsync(dropRow);
        Assert.Contains(dropSkill.Id, proposals.DroppedIds);
        Assert.Empty(vm.Proposals.Pending);
        Assert.True(vm.Proposals.HasNoPending);

        // Nothing waits: the tab goes away once it is left, and what was saved automatically stays reachable.
        Assert.Equal(0, Assert.Single(vm.Sections, s => s.IsProposals).Count);
        await vm.OpenImportCommand.ExecuteAsync(null);
        Assert.True(vm.ShowsImport);
        Assert.False(vm.IsSkills);
        Assert.DoesNotContain(vm.Sections, s => s.IsProposals || s.IsSelected);
        Assert.Contains("(0)", vm.ProposalsText, StringComparison.Ordinal);
        await vm.OpenProposalsCommand.ExecuteAsync(null);
        Assert.True(vm.IsProposals);
        Assert.Single(vm.Proposals.AutoSaved);
        await vm.SelectSectionCommand.ExecuteAsync(vm.Sections[0]);
        Assert.True(vm.IsSkills);
        Assert.DoesNotContain(vm.Sections, s => s.IsProposals);
    }

    [Fact]
    public async Task SettingsViewModel_loads_and_saves_auto_save_proposals_setting()
    {
        var proposals = new InMemoryProposalsClient { AutoSaveNew = false };
        var settingsService = new SettingsService(
            new MemorySettingsStore(),
            new Uri("http://127.0.0.1:47820/"),
            Path.GetTempPath(),
            new Uri("http://127.0.0.1:47820/"));

        using var vm = new SettingsViewModel(
            settingsService,
            new FakeThemes(),
            proposals: proposals);

        await vm.LoadCommand.ExecuteAsync(Ct);
        Assert.True(vm.HasProposalAutoSave);
        Assert.False(vm.AutoSaveProposals);

        vm.AutoSaveProposals = true;
        await vm.SaveTask;
        Assert.True(proposals.AutoSaveNew);
        Assert.Null(proposals.GitHubAccount);

        vm.ProposalGitHubAccount = "octocat";
        await vm.SaveProposalGitHubAccountCommand.ExecuteAsync(null);
        Assert.True(proposals.AutoSaveNew);
        Assert.Equal("octocat", proposals.GitHubAccount);
    }
}
