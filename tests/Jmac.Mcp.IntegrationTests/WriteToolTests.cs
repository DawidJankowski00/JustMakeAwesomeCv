using System.Text;
using System.Text.Json;
using Jmac.Desktop.Core.Accounts;
using Jmac.Desktop.Core.Files;
using Jmac.Desktop.Core.Mcp;
using Jmac.Desktop.Core.Offers;
using Jmac.Desktop.Core.Sync;
using Jmac.Mcp.Tools;
using Jmac.SharedKernel.Files;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;
using ModelContextProtocol;
using ModelContextProtocol.Protocol;

namespace Jmac.Mcp.IntegrationTests;

public sealed class WriteToolTests : IAsyncLifetime
{
    private readonly FakeTimeProvider _time = new(DateTimeOffset.UtcNow);
    private McpTestData _data = null!;
    private WriteGuard _guard = null!;
    private WriteTools _tools = null!;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        _data = await McpTestData.CreateAsync(Ct);
        var local = _data.Services.GetRequiredService<LocalData>();
        _guard = new WriteGuard(local, _time);
        _tools = new WriteTools(local, _guard);
    }

    public async ValueTask DisposeAsync()
    {
        _guard.Dispose();
        await _data.DisposeAsync();
    }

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
        await Assert.ThrowsAsync<McpException>(() => _tools.AddOfferNoteAsync(offer.Id, "A note", Ct));
        await Assert.ThrowsAsync<McpException>(() => _tools.CreateReminderAsync(offer.Id, DateTimeOffset.Now.AddDays(3).ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture), "Call back", Ct));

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
    public async Task Nothing_is_written_while_nobody_is_signed_in_to_the_desktop_app()
    {
        await AllowAsync();
        var accounts = _data.Services.GetRequiredService<LocalAccountData>();
        await accounts.ForgetAsync(Ct);

        // Signed out, the next sign-in clears the local copy: a change made now would be lost.
        var refused = await Assert.ThrowsAsync<McpException>(() => _tools.CreateOfferAsync("Tester", "Fabrikam", cancellationToken: Ct));
        Assert.Contains("signed in", refused.Message, StringComparison.Ordinal);
        Assert.Empty(await PendingAsync());

        await accounts.UseAsync(new Account("ada@example.com", "Ada", SignInMethod.Development), Ct);
        Assert.True((await _tools.CreateOfferAsync("Tester", "Fabrikam", cancellationToken: Ct)).Created);
    }

    [Fact]
    public async Task Calls_sent_at_once_save_a_posting_once()
    {
        await AllowAsync();

        var results = await Task.WhenAll(Enumerable.Range(0, WriteGuard.MaxPerMinute).Select(_ => Task.Run(
            () => _tools.CreateOfferAsync("Tester", "Fabrikam", "https://justjoin.it/job-offer/fabrikam-tester", cancellationToken: Ct), Ct)));

        Assert.Single(results, r => r.Created);
        Assert.Single(await PendingAsync());
        Assert.Single(await _data.Services.GetRequiredService<IOfferStore>().GetOffersAsync(Ct));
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
    public async Task Changes_of_cvs_have_limits_of_their_own()
    {
        await AllowAsync();
        for (var i = 0; i < WriteGuard.MaxPerMinute; i++)
        {
            await _guard.EnsureAllowedAsync(Ct);
        }

        // The other changes are used up; those of CVs are not, and the other way round a minute later.
        await Assert.ThrowsAsync<McpException>(() => _guard.EnsureAllowedAsync(Ct));
        for (var i = 0; i < WriteGuard.MaxCvEditsPerSession; i++)
        {
            if (i > 0 && i % WriteGuard.MaxCvEditsPerMinute == 0)
            {
                Assert.Contains("At most 30 changes of CVs a minute", (await Assert.ThrowsAsync<McpException>(() => _guard.EnsureCvEditAllowedAsync(Ct))).Message, StringComparison.Ordinal);
                _time.Advance(TimeSpan.FromMinutes(1));
            }

            await _guard.EnsureCvEditAllowedAsync(Ct);
        }

        _time.Advance(TimeSpan.FromMinutes(1));
        Assert.Contains("made 200 changes of CVs", (await Assert.ThrowsAsync<McpException>(() => _guard.EnsureCvEditAllowedAsync(Ct))).Message, StringComparison.Ordinal);
        await _guard.EnsureAllowedAsync(Ct);
    }

    [Fact]
    public void Edits_of_a_cv_are_logged_as_operations_and_places_only()
    {
        var arguments = new Dictionary<string, JsonElement>
        {
            ["cv"] = JsonDocument.Parse("\"main pl\"").RootElement,
            ["edits"] = JsonDocument.Parse(
                """
                [{"op":"replaceText","place":"experience[0].description","find":"SECRET","value":"SECRET"},
                 {"op":"set","place":"personal.phone","value":"SECRET"},
                 {"op":"SECRET","place":"SECRET"}, "SECRET"]
                """).RootElement,
        };

        Assert.Equal(
            "{\"cv\":\"main pl\",\"edits\":\"replaceText experience[0].description, set personal.phone, ? ?, ? ?\"}",
            CallLogFilter.Describe(arguments));
        Assert.Equal("{\"edits\":\"(not a list)\"}", CallLogFilter.Describe(new Dictionary<string, JsonElement> { ["edits"] = JsonDocument.Parse("\"SECRET\"").RootElement }));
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
    public async Task Adds_a_note_after_the_notes_here_and_queues_it_and_never_one_that_does_not_fit()
    {
        await AllowAsync();
        var offer = await _data.AddOfferAsync(".NET Developer", "Contoso", notes: "Recruiter: Ola", cancellationToken: Ct);

        var added = await _tools.AddOfferNoteAsync(offer.Id, "  Ask about the team size.  ", Ct);

        const string Notes = "Recruiter: Ola\n\nAsk about the team size.";
        Assert.Equal(Notes.Length, added.NotesLength);
        Assert.Equal(Notes, (await _data.Services.GetRequiredService<IOfferStore>().GetOfferAsync(offer.Id, Ct))!.Notes);
        var change = Assert.Single(await PendingAsync());
        Assert.Equal((PendingKind.AppendNote, offer.Id, "Ask about the team size."), (change.Kind, change.OfferId, change.Note));

        await Assert.ThrowsAsync<McpException>(() => _tools.AddOfferNoteAsync(offer.Id, "   ", Ct));
        await Assert.ThrowsAsync<McpException>(() => _tools.AddOfferNoteAsync(offer.Id, new string('n', OfferSync.MaxNoteLength + 1), Ct));
        await Assert.ThrowsAsync<McpException>(() => _tools.AddOfferNoteAsync(Guid.CreateVersion7(), "A note", Ct));
        var full = await _data.AddOfferAsync("Tester", "Fabrikam", notes: new string('o', OfferSync.MaxNotesLength - 3), cancellationToken: Ct);
        var refused = await Assert.ThrowsAsync<McpException>(() => _tools.AddOfferNoteAsync(full.Id, "abc", Ct));
        Assert.Contains("nothing was added", refused.Message, StringComparison.Ordinal);
        Assert.Single(await PendingAsync());
    }

    [Fact]
    public async Task Adds_a_reminder_here_and_queues_it_and_get_offer_shows_it()
    {
        await AllowAsync();
        var offer = await _data.AddOfferAsync(".NET Developer", "Contoso", cancellationToken: Ct);
        var day = DateTimeOffset.Now.AddDays(3).ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);

        var added = await _tools.CreateReminderAsync(offer.Id, day, "  Send the task  ", Ct);

        Assert.Equal("Send the task", added.Reminder.Text);
        Assert.Equal(day, added.Reminder.DueAt.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture));
        var change = Assert.Single(await PendingAsync());
        Assert.Equal((PendingKind.CreateReminder, offer.Id, added.Reminder.Id), (change.Kind, change.OfferId, change.Reminder!.Id));
        var document = await _data.Offers.GetOfferAsync(offer.Id, Ct);
        Assert.Equal(["Send the task"], document.UntrustedContent.Reminders.Select(r => r.Text));

        await Assert.ThrowsAsync<McpException>(() => _tools.CreateReminderAsync(offer.Id, "next Friday", "Call back", Ct));
        await Assert.ThrowsAsync<McpException>(() => _tools.CreateReminderAsync(offer.Id, "2001-01-01", "Call back", Ct));
        await Assert.ThrowsAsync<McpException>(() => _tools.CreateReminderAsync(offer.Id, DateTimeOffset.Now.AddYears(3).ToString("O", System.Globalization.CultureInfo.InvariantCulture), "Call back", Ct));
        await Assert.ThrowsAsync<McpException>(() => _tools.CreateReminderAsync(offer.Id, day, "   ", Ct));
        await Assert.ThrowsAsync<McpException>(() => _tools.CreateReminderAsync(offer.Id, day, new string('r', Reminder.MaxTextLength + 1), Ct));
        await Assert.ThrowsAsync<McpException>(() => _tools.CreateReminderAsync(Guid.CreateVersion7(), day, "Call back", Ct));
        Assert.Single(await PendingAsync());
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
    public async Task The_longest_name_gets_a_number_within_the_limit_and_a_longer_name_is_refused()
    {
        await AllowAsync();
        var offer = await _data.AddOfferAsync(".NET Developer", "Contoso", cancellationToken: Ct);
        var notes = await _data.AddFolderAsync(offer.Id, "Notes", FolderKind.Notes, cancellationToken: Ct);
        var stem = new string('n', WriteTools.MaxFileNameLength - 3);

        var first = await _tools.SaveFileToOfferFolderAsync(offer.Id, "Notes", stem + ".md", "one", Ct);
        var second = await _tools.SaveFileToOfferFolderAsync(offer.Id, "Notes", stem + ".md", "two", Ct);

        Assert.Equal(stem + ".md", first.Name);
        Assert.Equal(stem + " (2).md", second.Name);
        Assert.True(second.Name.Length <= FileRules.MaxFileNameLength);
        Assert.Equal("two", await File.ReadAllTextAsync(Path.Combine(notes, second.Name), Ct));
        await Assert.ThrowsAsync<McpException>(() => _tools.SaveFileToOfferFolderAsync(offer.Id, "Notes", stem + "n.md", "three", Ct));
        Assert.Equal(2, Directory.GetFiles(notes).Length);
    }

    [Fact]
    public async Task A_file_that_could_not_be_written_whole_is_removed()
    {
        var directory = Directory.CreateTempSubdirectory("jmac-write-").FullName;
        try
        {
            using var cancelled = new CancellationTokenSource();
            await cancelled.CancelAsync();

            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => WriteTools.WriteNewAsync(directory, "solution.md", new byte[WriteTools.MaxFileBytes], cancelled.Token));

            Assert.Empty(Directory.GetFiles(directory));
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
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

    [Fact]
    public async Task A_call_the_client_gave_up_on_is_logged_as_not_done()
    {
        await Assert.ThrowsAnyAsync<OperationCanceledException>(async () => await CallLogFilter.RecordAsync(
            _data.Services, "save_file_to_offer_folder", null, () => ValueTask.FromException<CallToolResult>(new OperationCanceledException())));

        var call = Assert.Single(await _data.Services.GetRequiredService<IMcpCallLog>().GetRecentAsync(10, Ct));
        Assert.Equal("save_file_to_offer_folder", call.Tool);
        Assert.False(call.Succeeded);
        Assert.Equal(CallLogFilter.Cancelled, call.Error);
    }

    [Fact]
    public void Content_that_is_not_text_stays_out_of_the_log_too()
    {
        var arguments = new Dictionary<string, JsonElement>
        {
            ["description"] = JsonDocument.Parse("[\"the offer's secret text\"]").RootElement,
            ["content"] = JsonDocument.Parse("{\"text\":\"the file's secret text\"}").RootElement,
            ["fileName"] = JsonDocument.Parse("\"solution.md\"").RootElement,
            ["text"] = JsonDocument.Parse("\"a secret note\"").RootElement,
        };

        var shown = CallLogFilter.Describe(arguments);

        Assert.DoesNotContain("secret", shown, StringComparison.Ordinal);
        Assert.Equal("{\"description\":\"(not text)\",\"content\":\"(not text)\",\"fileName\":\"solution.md\",\"text\":\"(13 characters)\"}", shown);
    }
}
