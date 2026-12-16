using Jmac.Desktop.Core.Accounts;
using Jmac.Desktop.Core.Cvs;
using Jmac.Desktop.Core.Offers;
using Jmac.Desktop.Core.Settings;
using Jmac.Desktop.Core.Users;
using Jmac.Desktop.Core.ViewModels;
using Microsoft.Extensions.Time.Testing;

namespace Jmac.Desktop.Core.Tests;

public sealed class FollowUpsTests
{
    private readonly MemorySettingsStore _settings = new();
    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 11, 20, 12, 0, 0, TimeSpan.Zero));

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private OfferSummary Offer(StageId stage, int daysAgo) =>
        OfferData.Summary("Dev", "Acme", stage) with { UpdatedAt = _time.GetUtcNow().AddDays(-daysAgo) };

    [Fact]
    public async Task An_open_offer_unchanged_for_a_week_waits_for_a_follow_up()
    {
        var followUps = new FollowUps(_settings, _time);
        var due = Offer(StageId.Applied, 7);
        var interview = Offer(StageId.TechnicalInterview, 10);
        var recent = Offer(StageId.Applied, 6);
        var rejected = Offer(StageId.Rejected, 30);
        var saved = Offer(StageId.Saved, 30);
        var job = Offer(StageId.JobOffer, 30);

        var result = await followUps.DueAsync([due, interview, recent, rejected, saved, job], Ct);

        Assert.Equal(new HashSet<Guid> { due.Id, interview.Id }, result);
    }

    [Fact]
    public async Task A_reminder_put_off_comes_back_after_a_week()
    {
        var followUps = new FollowUps(_settings, _time);
        var due = Offer(StageId.Applied, 10);

        await followUps.SnoozeAsync(due.Id, Ct);
        Assert.Empty(await followUps.DueAsync([due], Ct));

        _time.Advance(TimeSpan.FromDays(7));
        Assert.Single(await followUps.DueAsync([due], Ct));
    }

    [Fact]
    public async Task Waits_the_number_of_days_chosen()
    {
        var followUps = new FollowUps(_settings, _time);
        await followUps.SetDaysAsync(3, Ct);
        Assert.Single(await followUps.DueAsync([Offer(StageId.Applied, 3)], Ct));

        await followUps.SetDaysAsync(500, Ct);
        Assert.Equal(60, await followUps.DaysAsync(Ct));

        _settings.Values["reminders.days"] = "nonsense";
        Assert.Equal(FollowUps.DefaultDays, await followUps.DaysAsync(Ct));
    }
}

public sealed class BoardAndMatchTests : IDisposable
{
    private readonly UiCulture _culture = new("en-US");
    private readonly MemoryOfferStore _store = new();
    private readonly FakeOfferClient _client = new();
    private readonly FakeNetwork _network = new();
    private readonly MemoryPendingChanges _queue = new();
    private readonly MemorySettingsStore _settings = new();
    private readonly FakeShell _shell = new();
    private readonly FakeDrafts _drafts = new();
    private readonly FakeMatching _matching = new();
    private readonly FakeTimeProvider _time = new(DateTimeOffset.Parse("2026-11-20T12:00:00Z", System.Globalization.CultureInfo.InvariantCulture));
    private readonly FakeAuth _auth = new() { Current = new Account("ada@example.com", null, SignInMethod.Development) };

    public void Dispose() => _culture.Dispose();

    private OffersViewModel Create() => new(
        _store,
        TestSync.Create(_store, _queue, _client, _network),
        _queue,
        _client,
        _network,
        new FakeNavigator(),
        _auth,
        _shell,
        new FakeOfferFiles(),
        TestSync.MainCvs(),
        new FollowUps(_settings, _time),
        _matching,
        new WebApp(new SettingsService(_settings, new Uri("https://api.example.com/"), Path.GetTempPath(), new Uri("https://app.example.com/"))),
        drafts: _drafts);

    private OfferDetail ServerOffer(string title, StageId stage = StageId.Applied, int daysAgo = 1)
    {
        var offer = OfferData.Detail(OfferData.Summary(title, "Acme", stage) with { UpdatedAt = _time.GetUtcNow().AddDays(-daysAgo) });
        _client.Offers[offer.Summary.Id] = offer;
        return offer;
    }

    [Fact]
    public async Task Shows_the_offers_as_a_board_of_stages_and_moves_a_card()
    {
        var developer = ServerOffer("Developer");
        ServerOffer("Tester", StageId.TechnicalInterview);
        var model = Create();
        await model.LoadCommand.ExecuteAsync(null);

        model.IsBoard = true;

        Assert.Equal(["Saved (0)", "Applied (1)", "Technical interview (1)", "Rejected (0)"], model.Columns.Select(c => c.Header));
        var card = model.Columns[1].Cards.Single();

        await model.MoveCommand.ExecuteAsync(new BoardMove(card, StageId.Rejected));
        Assert.Equal(StageId.Rejected, _client.Offers[developer.Summary.Id].Summary.Stage);
        Assert.Equal("Developer", model.Columns.Single(c => c.Stage == StageId.Rejected).Cards.Single().Title);

        // The keyboard's way: one column left.
        await model.MoveLeftCommand.ExecuteAsync(model.Columns.Single(c => c.Stage == StageId.Rejected).Cards.Single());
        Assert.Equal(StageId.TechnicalInterview, _client.Offers[developer.Summary.Id].Summary.Stage);

        model.IsBoard = false;
        Assert.Empty(model.Columns);
    }

    [Fact]
    public async Task Shows_the_offers_that_wait_for_a_follow_up_and_puts_one_off()
    {
        var due = ServerOffer("Developer", daysAgo: 9);
        ServerOffer("Tester", daysAgo: 2);
        var model = Create();
        await model.LoadCommand.ExecuteAsync(null);

        Assert.Equal("Offers waiting for your follow-up: 1.", model.FollowUpText);
        Assert.Contains("follow up", model.Offers.Single(o => o.Offer.Id == due.Summary.Id).AccessibleName, StringComparison.Ordinal);

        model.FollowUpOnly = true;
        Assert.Equal("Developer", Assert.Single(model.Offers).Title);

        model.Selected = model.Offers.Single();
        await model.DetailTask;
        await model.SnoozeFollowUpCommand.ExecuteAsync(null);

        Assert.Null(model.FollowUpText);
        Assert.Empty(model.Offers);
    }

    [Fact]
    public async Task Checks_the_match_of_the_selected_offer_on_request_and_opens_the_tailoring()
    {
        var offer = ServerOffer("Developer");
        _matching.Answer = new OfferMatch(82, ["C#", ".NET"], ["Kafka"]);
        var model = Create();
        await model.LoadCommand.ExecuteAsync(null);
        model.Selected = model.Offers.Single();
        await model.DetailTask;
        Assert.Empty(_matching.Calls);

        await model.CheckMatchCommand.ExecuteAsync(null);
        await model.OpenTailorCommand.ExecuteAsync(null);

        Assert.Equal(new MatchView("Match: 82%", "You have: C#, .NET", "Missing: Kafka"), model.Match);
        Assert.Equal([offer.Summary.Id], _matching.Calls);
        Assert.Equal([$"open:https://app.example.com/offers/{offer.Summary.Id:D}/tailor"], _shell.Calls);
    }

    [Fact]
    public async Task Shows_the_newest_cv_draft_claude_prepared_and_opens_it_for_review()
    {
        var offer = ServerOffer("Developer");
        var older = new CvDraft(Guid.CreateVersion7(), offer.Summary.Id, null, "pl", "claude-code", new DateTimeOffset(2026, 12, 1, 10, 0, 0, TimeSpan.Zero));
        var newest = older with { Id = Guid.CreateVersion7(), CreatedAt = new DateTimeOffset(2026, 12, 2, 10, 0, 0, TimeSpan.Zero) };
        _drafts.Waiting[offer.Summary.Id] = [older, newest];
        var other = ServerOffer("Tester");
        var model = Create();
        await model.LoadCommand.ExecuteAsync(null);

        model.Selected = model.Offers.Single(o => o.Offer.Id == offer.Summary.Id);
        await model.DetailTask;

        Assert.Equal(newest, model.Draft);
        Assert.StartsWith("Claude prepared 2 CV draft(s) for this offer (the newest on ", model.DraftText, StringComparison.Ordinal);
        Assert.True(model.ReviewDraftCommand.CanExecute(null));
        await model.ReviewDraftCommand.ExecuteAsync(null);
        Assert.Equal([$"open:https://app.example.com/offers/{offer.Summary.Id:D}/tailor?draft={newest.Id:D}"], _shell.Calls);

        // Another offer without drafts hides the panel; a failure too, and offline the account is not asked.
        model.Selected = model.Offers.Single(o => o.Offer.Id == other.Summary.Id);
        await model.DetailTask;
        Assert.Null(model.Draft);
        Assert.False(model.ReviewDraftCommand.CanExecute(null));

        _drafts.Failure = new ApiUnavailableException("offline");
        model.Selected = model.Offers.Single(o => o.Offer.Id == offer.Summary.Id);
        await model.DetailTask;
        Assert.Null(model.Draft);

        _drafts.Failure = null;
        _network.IsOnline = false;
        var asked = _drafts.Calls;
        model.Selected = model.Offers.Single(o => o.Offer.Id == other.Summary.Id);
        await model.DetailTask;
        model.Selected = model.Offers.Single(o => o.Offer.Id == offer.Summary.Id);
        await model.DetailTask;
        Assert.Equal(asked, _drafts.Calls);
        Assert.Null(model.Draft);
    }

    [Theory]
    [InlineData("offline", "Offline: the match needs the server.")]
    [InlineData("unavailable", "The AI is busy or the daily limit is reached. Try later.")]
    [InlineData("refused", "The match cannot be checked: add your profile and a main CV first.")]
    public async Task Says_why_the_match_cannot_be_checked(string reason, string message)
    {
        ServerOffer("Developer");
        var model = Create();
        await model.LoadCommand.ExecuteAsync(null);
        model.Selected = model.Offers.Single();
        await model.DetailTask;
        _network.IsOnline = reason != "offline";
        _matching.Failure = reason switch
        {
            "unavailable" => new ApiUnavailableException("429"),
            "refused" => new ApiRejectedException("profile_empty", "422"),
            _ => null,
        };

        await model.CheckMatchCommand.ExecuteAsync(null);

        Assert.Equal(message, model.DetailMessage);
        Assert.Null(model.Match);
        Assert.False(model.IsMatching);
    }

    [Fact]
    public async Task The_palette_finds_offers_pages_and_actions()
    {
        var offer = ServerOffer("Developer");
        ServerOffer("Tester");
        var navigator = new FakeNavigator();
        var offers = Create();
        await offers.LoadCommand.ExecuteAsync(null);
        var palette = new CommandPaletteViewModel(offers, navigator);
        var closed = 0;
        palette.Done += (_, _) => closed++;

        palette.Open();
        Assert.Contains(palette.Items, item => item.Title == "Main CVs");
        Assert.DoesNotContain(palette.Items, item => item.Title == "Developer");

        palette.Query = "devel";
        Assert.Equal("Developer", palette.Items.Single(i => i.Detail is not null).Title);
        await palette.RunCommand.ExecuteAsync(null);
        Assert.Equal([$"offers:{offer.Summary.Id}"], navigator.Visits);
        Assert.Equal(1, closed);

        palette.Query = "main cv";
        await palette.RunCommand.ExecuteAsync(null);
        Assert.Equal("page:MainCvs", navigator.Visits[^1]);
    }

    [Fact]
    public async Task The_palette_opens_a_section_of_the_settings()
    {
        var link = new SettingsLink();
        var navigator = new FakeNavigator();
        var palette = new CommandPaletteViewModel(Create(), navigator, link);
        palette.Open();
        Assert.DoesNotContain(palette.Items, item => item.Title == "Settings: Updates");

        palette.Query = "updates";
        await palette.RunCommand.ExecuteAsync(null);

        Assert.Equal(SettingsSection.Updates, link.Take());
        Assert.Equal("page:Settings", navigator.Visits[^1]);
    }

    [Fact]
    public async Task The_palette_moves_the_selected_offer_to_another_stage()
    {
        var offer = ServerOffer("Developer");
        var offers = Create();
        await offers.LoadCommand.ExecuteAsync(null);
        offers.Selected = offers.Offers.Single();
        await offers.DetailTask;
        var palette = new CommandPaletteViewModel(offers, new FakeNavigator());
        palette.Open();

        palette.Query = "move to: tech";
        await palette.RunCommand.ExecuteAsync(palette.Items.Single());

        Assert.Equal(StageId.TechnicalInterview, _client.Offers[offer.Summary.Id].Summary.Stage);
    }

    private sealed class FakeDrafts : ICvDraftClient
    {
        public Dictionary<Guid, IReadOnlyList<CvDraft>> Waiting { get; } = [];

        public Exception? Failure { get; set; }

        public int Calls { get; private set; }

        public Task<CvDraftCreated> CreateAsync(Guid offerId, CvDraftProposal proposal, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<IReadOnlyList<CvDraft>> GetAsync(Guid offerId, CancellationToken cancellationToken)
        {
            Calls++;
            return Failure is not null ? Task.FromException<IReadOnlyList<CvDraft>>(Failure) : Task.FromResult(Waiting.GetValueOrDefault(offerId) ?? []);
        }
    }

    private sealed class FakeMatching : IOfferMatching
    {
        public OfferMatch Answer { get; set; } = new(null, [], []);

        public Exception? Failure { get; set; }

        public List<Guid> Calls { get; } = [];

        public Task<OfferMatch> MatchAsync(Guid offerId, CancellationToken cancellationToken)
        {
            Calls.Add(offerId);
            return Failure is { } failure ? Task.FromException<OfferMatch>(failure) : Task.FromResult(Answer);
        }
    }
}

public sealed class WebAddressSettingsTests
{
    private readonly MemorySettingsStore _store = new();

    [Fact]
    public async Task Saves_the_web_apps_address_and_refuses_a_wrong_one()
    {
        using var culture = new UiCulture("en-US");
        var service = new SettingsService(_store, new Uri("https://api.example.com/"), Path.GetTempPath(), new Uri("http://localhost:5173/"));
        var model = new SettingsViewModel(service, new FakeThemes());
        await model.LoadCommand.ExecuteAsync(null);
        Assert.Equal("http://localhost:5173/", model.WebAddress);

        model.WebAddress = "app.example.com";
        await model.SaveWebAddressCommand.ExecuteAsync(null);
        Assert.Equal(("Enter the full http or https address of the web app.", true), (model.WebAddressNote.Text, model.WebAddressNote.IsError));
        Assert.True(model.IsWebAddressChanged);

        model.WebAddress = "https://app.example.com/";
        await model.SaveWebAddressCommand.ExecuteAsync(null);
        Assert.False(model.WebAddressNote.IsError);
        Assert.False(model.IsWebAddressChanged);
        Assert.Equal(new Uri("https://app.example.com/"), (await service.LoadAsync(TestContext.Current.CancellationToken)).WebBaseUrl);
    }
}
