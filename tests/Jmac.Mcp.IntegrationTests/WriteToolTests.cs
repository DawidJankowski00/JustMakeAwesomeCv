using System.Text;
using Jmac.Desktop.Core.Files;
using Jmac.Desktop.Core.Mcp;
using Jmac.Desktop.Core.Offers;
using Jmac.Desktop.Core.Sync;
using Jmac.Mcp.Tools;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;
using ModelContextProtocol;

namespace Jmac.Mcp.IntegrationTests;

public sealed class WriteToolTests : IAsyncLifetime
{
    private readonly FakeTimeProvider _time = new(DateTimeOffset.UtcNow);
    private McpTestData _data = null!;
    private WriteTools _tools = null!;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        _data = await McpTestData.CreateAsync(Ct);
        var local = _data.Services.GetRequiredService<LocalData>();
        _tools = new WriteTools(local, new WriteGuard(local, _time));
    }

    public async ValueTask DisposeAsync() => await _data.DisposeAsync();

    private Task AllowAsync(bool allowed = true) => _data.Services.GetRequiredService<McpSettings>().SetWritesAllowedAsync(allowed, Ct);

    private Task<IReadOnlyList<PendingChange>> PendingAsync() => _data.Services.GetRequiredService<IPendingChanges>().GetAsync(Ct);

    [Fact]
    public async Task Nothing_is_written_until_the_user_allows_changes()
    {
        var offer = await _data.AddOfferAsync(".NET Developer", "Contoso", StageId.Applied, cancellationToken: Ct);
        var tasks = await _data.AddFolderAsync(offer.Id, "Recruitment tasks", FolderKind.RecruitmentTask, cancellationToken: Ct);

        await Assert.ThrowsAsync<McpException>(() => _tools.CreateOfferAsync("Tester", "Fabrikam", cancellationToken: Ct));
        await Assert.ThrowsAsync<McpException>(() => _tools.UpdateOfferStageAsync(offer.Id, "Rejected", Ct));
        var refused = await Assert.ThrowsAsync<McpException>(() => _tools.SaveFileToOfferFolderAsync(offer.Id, "Recruitment tasks", "solution.md", "# Solution", Ct));

        Assert.Contains("Let Claude make changes", refused.Message, StringComparison.Ordinal);
        Assert.Empty(await PendingAsync());
        Assert.Single(await _data.Services.GetRequiredService<IOfferStore>().GetOffersAsync(Ct));
        Assert.Equal(StageId.Applied, (await _data.Services.GetRequiredService<IOfferStore>().GetOfferAsync(offer.Id, Ct))!.Summary.Stage);
        Assert.Empty(Directory.GetFiles(tasks));

        // Turned off again after allowing: refused again, at once.
        await AllowAsync();
        await _tools.UpdateOfferStageAsync(offer.Id, "HrContact", Ct);
        await AllowAsync(false);
        await Assert.ThrowsAsync<McpException>(() => _tools.UpdateOfferStageAsync(offer.Id, "Rejected", Ct));
    }

    [Fact]
    public async Task Saves_a_new_offer_here_and_queues_it_for_the_sync()
    {
        await AllowAsync();

        var created = await _tools.CreateOfferAsync(
            " Tester ", "Fabrikam", "https://justjoin.it/job-offer/fabrikam-tester", "Kraków", "remote", "We test things.", "Applied", Ct);

        Assert.True(created.Created);
        Assert.Equal("Tester", created.Offer.Title);
        Assert.Equal("Applied", created.Offer.Stage);
        Assert.Equal("JustJoinIt", created.Offer.Source);
        var saved = await _data.Services.GetRequiredService<IOfferStore>().GetOfferAsync(created.Offer.Id, Ct);
        Assert.Equal("We test things.", saved!.DescriptionText);
        var change = Assert.Single(await PendingAsync());
        Assert.Equal(PendingKind.CreateOffer, change.Kind);
        Assert.Equal(created.Offer.Id, change.OfferId);
        Assert.Equal(new NewOffer("https://justjoin.it/job-offer/fabrikam-tester", "Tester", "Fabrikam", "Kraków", WorkMode.Remote, "We test things.", StageId.Applied, created.Offer.Id), change.Offer);
    }

    [Fact]
    public async Task The_same_posting_is_not_saved_twice()
    {
        var existing = await _data.AddOfferAsync("Tester", "Fabrikam", url: "https://justjoin.it/job-offer/fabrikam-tester", cancellationToken: Ct);

        // Not even allowed: finding a saved offer changes nothing.
        var again = await _tools.CreateOfferAsync("Tester (copy)", "Fabrikam", "https://www.justjoin.it/job-offer/fabrikam-tester?utm_source=x", cancellationToken: Ct);

        Assert.False(again.Created);
        Assert.Equal(existing.Id, again.Offer.Id);
        Assert.Empty(await PendingAsync());
    }

    [Theory]
    [InlineData("", "Fabrikam", null, null, null)]
    [InlineData("Tester", " ", null, null, null)]
    [InlineData("Tester", "Fabrikam", "ftp://example.com/offer", null, null)]
    [InlineData("Tester", "Fabrikam", null, "Moon", null)]
    [InlineData("Tester", "Fabrikam", null, null, "Hired")]
    public async Task Refuses_a_new_offer_with_wrong_values(string title, string company, string? url, string? workMode, string? stage)
    {
        await AllowAsync();

        await Assert.ThrowsAsync<McpException>(() => _tools.CreateOfferAsync(title, company, url, workMode: workMode, stage: stage, cancellationToken: Ct));
        await Assert.ThrowsAsync<McpException>(() => _tools.CreateOfferAsync(new string('t', 301), "Fabrikam", cancellationToken: Ct));
        await Assert.ThrowsAsync<McpException>(() => _tools.CreateOfferAsync("Tester", "Fabrikam", description: new string('d', 60_001), cancellationToken: Ct));
        Assert.Empty(await PendingAsync());
    }

    [Fact]
    public async Task Changes_a_stage_here_and_queues_it_and_changes_nothing_for_the_same_stage()
    {
        await AllowAsync();
        var offer = await _data.AddOfferAsync(".NET Developer", "Contoso", StageId.Applied, cancellationToken: Ct);

        var same = await _tools.UpdateOfferStageAsync(offer.Id, "applied", Ct);
        var moved = await _tools.UpdateOfferStageAsync(offer.Id, "TechnicalInterview", Ct);

        Assert.False(same.Changed);
        Assert.True(moved.Changed);
        Assert.Equal("Applied", moved.PreviousStage);
        Assert.Equal("TechnicalInterview", moved.Offer.Stage);
        var change = Assert.Single(await PendingAsync());
        Assert.Equal((PendingKind.ChangeStage, offer.Id, StageId.TechnicalInterview), (change.Kind, change.OfferId, change.Stage));
        await Assert.ThrowsAsync<McpException>(() => _tools.UpdateOfferStageAsync(Guid.CreateVersion7(), "Rejected", Ct));
        await Assert.ThrowsAsync<McpException>(() => _tools.UpdateOfferStageAsync(offer.Id, "Hired", Ct));
    }

    [Fact]
    public async Task At_most_five_changes_a_minute_and_twenty_a_session()
    {
        await AllowAsync();
        var offer = await _data.AddOfferAsync(".NET Developer", "Contoso", StageId.Applied, cancellationToken: Ct);
        string[] stages = ["HrContact", "TechnicalInterview"];

        for (var i = 0; i < WriteGuard.MaxPerMinute; i++)
        {
            await _tools.UpdateOfferStageAsync(offer.Id, stages[i % 2], Ct);
        }

        var tooFast = await Assert.ThrowsAsync<McpException>(() => _tools.UpdateOfferStageAsync(offer.Id, "Applied", Ct));
        Assert.Contains("a minute", tooFast.Message, StringComparison.Ordinal);

        for (var done = WriteGuard.MaxPerMinute; done < WriteGuard.MaxPerSession; done++)
        {
            if (done % WriteGuard.MaxPerMinute == 0)
            {
                _time.Advance(TimeSpan.FromMinutes(1));
            }

            await _tools.UpdateOfferStageAsync(offer.Id, stages[done % 2], Ct);
        }

        _time.Advance(TimeSpan.FromMinutes(1));
        var tooMany = await Assert.ThrowsAsync<McpException>(() => _tools.UpdateOfferStageAsync(offer.Id, "Applied", Ct));
        Assert.Contains("this session", tooMany.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(WriteGuard.MaxPerSession, (await PendingAsync()).Count);
    }

    [Fact]
    public async Task Saves_a_text_file_in_a_folder_by_name_or_kind_and_never_overwrites()
    {
        await AllowAsync();
        var offer = await _data.AddOfferAsync(".NET Developer", "Contoso", StageId.RecruitmentTask, cancellationToken: Ct);
        var tasks = await _data.AddFolderAsync(offer.Id, "Recruitment tasks", FolderKind.RecruitmentTask, cancellationToken: Ct);
        await File.WriteAllTextAsync(Path.Combine(tasks, "solution.md"), "the user's own", Ct);

        var byKind = await _tools.SaveFileToOfferFolderAsync(offer.Id, "recruitmenttask", "solution.md", "# Rozwiązanie — łączność", Ct);
        var byName = await _tools.SaveFileToOfferFolderAsync(offer.Id, "Recruitment tasks", "parser.py", "print('hi')", Ct);

        Assert.Equal("solution (2).md", byKind.Name);
        Assert.Equal("the user's own", await File.ReadAllTextAsync(Path.Combine(tasks, "solution.md"), Ct));
        Assert.Equal("# Rozwiązanie — łączność", await File.ReadAllTextAsync(Path.Combine(tasks, "solution (2).md"), Encoding.UTF8, Ct));
        Assert.True(byKind.SentToAccount);
        Assert.False(byName.SentToAccount);
        Assert.Equal("Recruitment tasks", byName.Folder);
        Assert.Equal("# Rozwiązanie — łączność", (await _data.Files.ReadOfferFileAsync(offer.Id, byKind.Id, cancellationToken: Ct)).UntrustedContent);
    }

    [Theory]
    [InlineData("../escape.md")]
    [InlineData("sub/file.md")]
    [InlineData("sub\\file.md")]
    [InlineData(".jmac.json")]
    [InlineData(".hidden.md")]
    [InlineData("tool.exe")]
    [InlineData("noextension")]
    [InlineData("name.md.")]
    [InlineData("CON.md")]
    [InlineData("a<b>.md")]
    [InlineData("")]
    public async Task Refuses_a_file_name_that_is_not_a_plain_text_file_name(string fileName)
    {
        await AllowAsync();
        var offer = await _data.AddOfferAsync(".NET Developer", "Contoso", cancellationToken: Ct);
        var notes = await _data.AddFolderAsync(offer.Id, "Notes", FolderKind.Notes, cancellationToken: Ct);

        await Assert.ThrowsAsync<McpException>(() => _tools.SaveFileToOfferFolderAsync(offer.Id, "Notes", fileName, "text", Ct));

        Assert.Empty(Directory.GetFiles(notes));
        Assert.Empty(Directory.GetFiles(Path.GetDirectoryName(notes)!));
    }

    [Fact]
    public async Task Refuses_too_much_content_a_hidden_or_unknown_folder_and_a_folder_that_is_a_link()
    {
        await AllowAsync();
        var offer = await _data.AddOfferAsync(".NET Developer", "Contoso", cancellationToken: Ct);
        var notes = await _data.AddFolderAsync(offer.Id, "Notes", FolderKind.Notes, cancellationToken: Ct);
        await _data.AddFolderAsync(offer.Id, "Personal", localOnly: true, cancellationToken: Ct);

        await Assert.ThrowsAsync<McpException>(() => _tools.SaveFileToOfferFolderAsync(offer.Id, "Notes", "big.md", new string('x', WriteTools.MaxFileBytes + 1), Ct));
        await Assert.ThrowsAsync<McpException>(() => _tools.SaveFileToOfferFolderAsync(offer.Id, "Personal", "a.md", "x", Ct));
        var unknown = await Assert.ThrowsAsync<McpException>(() => _tools.SaveFileToOfferFolderAsync(offer.Id, "Elsewhere", "a.md", "x", Ct));
        Assert.Contains("Notes", unknown.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("Personal", unknown.Message, StringComparison.Ordinal);
        Assert.Empty(Directory.GetFiles(notes));

        Directory.Delete(notes);
        FileToolTests.LinkFolder(notes, _data.Outside);
        try
        {
            await Assert.ThrowsAsync<McpException>(() => _tools.SaveFileToOfferFolderAsync(offer.Id, "Notes", "a.md", "x", Ct));
            Assert.Empty(Directory.GetFiles(_data.Outside));
        }
        finally
        {
            Directory.Delete(notes);
        }
    }

    [Fact]
    public async Task An_offer_without_folders_yet_says_the_desktop_app_makes_them()
    {
        await AllowAsync();
        var offer = await _data.AddOfferAsync(".NET Developer", "Contoso", cancellationToken: Ct);

        var refused = await Assert.ThrowsAsync<McpException>(() => _tools.SaveFileToOfferFolderAsync(offer.Id, "Notes", "a.md", "x", Ct));

        Assert.Contains("no folders", refused.Message, StringComparison.Ordinal);
    }
}

public sealed class CallLogTests : IAsyncLifetime
{
    private McpTestData _data = null!;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync() => _data = await McpTestData.CreateAsync(Ct);

    public async ValueTask DisposeAsync() => await _data.DisposeAsync();

    [Fact]
    public async Task Keeps_the_latest_thousand_calls_newest_first_and_clips_long_values()
    {
        var log = _data.Services.GetRequiredService<IMcpCallLog>();
        var start = DateTimeOffset.UtcNow;
        for (var i = 0; i < 1005; i++)
        {
            await log.AddAsync(new McpCall(start.AddSeconds(i), $"tool {i}", "{}", Succeeded: true, Error: null), Ct);
        }

        await log.AddAsync(new McpCall(start.AddHours(1), "long", new string('a', 5000), Succeeded: false, new string('e', 5000)), Ct);

        var calls = await log.GetRecentAsync(2000, Ct);
        Assert.Equal(1000, calls.Count);
        Assert.Equal("long", calls[0].Tool);
        Assert.Equal(1000, calls[0].Arguments.Length);
        Assert.Equal(500, calls[0].Error!.Length);
        Assert.Equal("tool 1004", calls[1].Tool);
        Assert.Equal("tool 6", calls[^1].Tool);
    }
}
