using Jmac.Desktop.Core.Accounts;
using Jmac.Desktop.Core.Offers;
using Jmac.Desktop.Core.Users;
using Jmac.Desktop.Core.ViewModels;

namespace Jmac.Desktop.Core.Tests;

/// <summary>The offer list when answers arrive late or out of order, and when accounts change.</summary>
public sealed class OffersViewModelRaceTests : IDisposable
{
    private readonly UiCulture _culture = new("en-US");
    private readonly MemoryOfferStore _store = new();
    private readonly FakeOfferClient _client = new();
    private readonly FakeNetwork _network = new();
    private readonly MemoryPendingChanges _queue = new();
    private readonly FakeOfferFiles _files = new();
    private readonly FakeNavigator _navigator = new();
    private readonly FakeAuth _auth = new() { Current = new Account("ada@example.com", "Ada", SignInMethod.Development) };

    public void Dispose() => _culture.Dispose();

    private OffersViewModel Create() =>
        new(_store, TestSync.Create(_store, _queue, _client, _network), _queue, _client, _network, _navigator, _auth, new FakeShell(), _files, TestSync.MainCvs());

    private OfferDetail ServerOffer(string title, string company = "Acme", DateTimeOffset? applied = null)
    {
        var offer = OfferData.Detail(OfferData.Summary(title, company, applied: applied));
        _client.Offers[offer.Summary.Id] = offer with { DescriptionText = $"Opis {title}" };
        return offer;
    }

    private static DateTimeOffset Day(int day) => new(2026, 11, day, 10, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task A_late_answer_for_the_previous_offer_never_replaces_the_selected_one()
    {
        var a = ServerOffer("A");
        var b = ServerOffer("B");
        var model = Create();
        await model.LoadCommand.ExecuteAsync(null);
        var slowA = new TaskCompletionSource();
        _client.DetailGates[a.Summary.Id] = slowA;

        model.Selected = model.Offers.Single(o => o.Title == "A");
        var loadingA = model.DetailTask;
        model.Selected = model.Offers.Single(o => o.Title == "B");
        await model.DetailTask;
        slowA.SetResult();
        await loadingA;

        Assert.Equal(b.Summary.Id, model.Detail?.Offer.Id);
        Assert.Equal("Opis B", model.Detail?.Detail.DescriptionText);
        Assert.False(model.IsDetailBusy);
        Assert.Null(model.DetailMessage);
    }

    [Fact]
    public async Task A_late_failure_for_the_previous_offer_leaves_the_selected_one_alone()
    {
        var a = ServerOffer("A");
        ServerOffer("B");
        var model = Create();
        await model.LoadCommand.ExecuteAsync(null);
        var slowA = new TaskCompletionSource();
        _client.DetailGates[a.Summary.Id] = slowA;

        model.Selected = model.Offers.Single(o => o.Title == "A");
        var loadingA = model.DetailTask;
        model.Selected = model.Offers.Single(o => o.Title == "B");
        await model.DetailTask;
        _client.Failure = new ApiUnavailableException("down");
        slowA.SetResult();
        await loadingA;

        Assert.Equal("B", model.Detail?.Offer.Title);
        Assert.Null(model.DetailMessage);
        Assert.False(model.IsDetailBusy);
    }

    [Fact]
    public async Task A_stage_change_finishing_after_another_offer_was_selected_updates_only_the_list()
    {
        var a = ServerOffer("A");
        ServerOffer("B");
        var model = Create();
        await model.LoadCommand.ExecuteAsync(null);
        model.Selected = model.Offers.Single(o => o.Title == "A");
        await model.DetailTask;
        var slowStage = new TaskCompletionSource();
        _client.StageGate = slowStage;

        model.DetailStage = model.Stages.Single(s => s.Value == StageId.TechnicalInterview);
        var changing = model.DetailTask;
        model.Selected = model.Offers.Single(o => o.Title == "B");
        await model.DetailTask;
        slowStage.SetResult();
        await changing;

        Assert.Equal("B", model.Detail?.Offer.Title);
        Assert.Equal(StageId.Applied, model.DetailStage?.Value);
        Assert.Null(model.DetailMessage);
        Assert.Equal("Technical interview", model.Offers.Single(o => o.Offer.Id == a.Summary.Id).StageLabel);
    }

    [Fact]
    public async Task Refreshes_once_when_loading_and_refreshing_overlap()
    {
        ServerOffer("A");
        var slowList = new TaskCompletionSource();
        _client.ListGate = slowList;
        var model = Create();

        var loading = model.LoadCommand.ExecuteAsync(null);
        var refreshing = model.RefreshCommand.ExecuteAsync(null);
        slowList.SetResult();
        await Task.WhenAll(loading, refreshing);

        Assert.Equal(1, _client.Calls.Count(c => c == "offers"));
        Assert.Single(model.Offers);
        Assert.False(model.IsRefreshing);
    }

    [Fact]
    public async Task Offers_equal_in_the_sorted_column_are_newest_first_in_both_directions()
    {
        ServerOffer("Old", "Acme", Day(1));
        ServerOffer("New", "Acme", Day(9));
        ServerOffer("Other", "Beta", Day(5));
        var model = Create();
        await model.LoadCommand.ExecuteAsync(null);

        model.SortCommand.Execute(OfferSort.Company);
        Assert.Equal(["New", "Old", "Other"], model.Offers.Select(o => o.Title));

        model.SortCommand.Execute(OfferSort.Company);
        Assert.Equal(["Other", "New", "Old"], model.Offers.Select(o => o.Title));
    }

    [Fact]
    public async Task Column_headers_show_and_say_the_sort_direction()
    {
        var model = Create();
        await model.LoadCommand.ExecuteAsync(null);

        Assert.Equal("Applied ↓", model.AppliedColumn.Text);
        Assert.Equal("Applied, sorted descending", model.AppliedColumn.Description);
        Assert.Equal("Position", model.TitleColumn.Text);

        model.SortCommand.Execute(OfferSort.Title);

        Assert.Equal("Position ↑", model.TitleColumn.Text);
        Assert.Equal("Position, sorted ascending", model.TitleColumn.Description);
        Assert.Equal("Applied", model.AppliedColumn.Text);
    }

    [Fact]
    public async Task Another_account_never_sees_the_previous_accounts_offers()
    {
        ServerOffer("Ada's offer");
        var model = Create();
        await model.LoadCommand.ExecuteAsync(null);
        model.Selected = model.Offers.Single();
        await model.DetailTask;

        // Bob signs in on the same computer, offline: the local copy was cleared at sign-in.
        await _store.ClearAsync(CancellationToken.None);
        _auth.Current = new Account("bob@example.com", null, SignInMethod.Development);
        _network.IsOnline = false;
        await model.LoadCommand.ExecuteAsync(null);

        Assert.Empty(model.Offers);
        Assert.Null(model.Selected);
        Assert.Null(model.Detail);
    }

    [Fact]
    public async Task Forgets_the_shown_offers_when_the_session_ends()
    {
        ServerOffer("A");
        var model = Create();
        await model.LoadCommand.ExecuteAsync(null);
        model.Search = "A";
        _client.Failure = new SessionExpiredException("401");

        await model.RefreshCommand.ExecuteAsync(null);

        Assert.Empty(model.Offers);
        Assert.Equal(string.Empty, model.Search);
        Assert.Equal(["sign-in"], _navigator.Visits);
    }

    [Fact]
    public async Task Says_when_the_server_refuses_the_sync_after_a_stage_change()
    {
        ServerOffer("A");
        var model = Create();
        await model.LoadCommand.ExecuteAsync(null);
        model.Selected = model.Offers.Single();
        await model.DetailTask;
        _client.FeedFailure = new ApiRejectedException(null, "403");

        model.DetailStage = model.Stages.Single(s => s.Value == StageId.Rejected);
        await model.DetailTask;

        Assert.StartsWith("The server refused the request", model.Status, StringComparison.Ordinal);
        Assert.False(model.IsDetailBusy);
        Assert.Equal("Rejected", model.Offers.Single().StageLabel);
    }

    [Fact]
    public async Task A_sync_in_the_background_keeps_a_problem_until_the_user_refreshes()
    {
        var existing = ServerOffer("Saved on the web");
        var offline = new Jmac.Desktop.Core.Sync.PendingChange(
            Guid.NewGuid(), Jmac.Desktop.Core.Sync.PendingKind.CreateOffer, Guid.NewGuid(),
            new NewOffer("https://justjoin.it/job-offer/a", "Added offline", "Acme", null, WorkMode.Remote, null, StageId.Applied),
            null, Guid.NewGuid(), DateTimeOffset.UnixEpoch);
        _queue.Changes.Add(offline with { Offer = offline.Offer! with { Id = offline.OfferId } });
        _client.CreateFailure = new DuplicateOfferException(existing.Summary.Id);
        var model = Create();

        await model.LoadCommand.ExecuteAsync(null);
        Assert.StartsWith("\"Added offline\" was already saved", model.Status, StringComparison.Ordinal);

        // The timer and showing the page again sync in the background: the problem stays.
        await model.LoadCommand.ExecuteAsync(null);
        Assert.StartsWith("\"Added offline\" was already saved", model.Status, StringComparison.Ordinal);

        await model.RefreshCommand.ExecuteAsync(null);
        Assert.Null(model.Status);
    }

    [Fact]
    public async Task Says_when_the_server_refuses_a_refresh_or_a_stage_change()
    {
        ServerOffer("A");
        var model = Create();
        await model.LoadCommand.ExecuteAsync(null);
        model.Selected = model.Offers.Single();
        await model.DetailTask;

        _client.StageFailure = new ApiRejectedException("validation_failed", "400");
        model.DetailStage = model.Stages.Single(s => s.Value == StageId.Rejected);
        await model.DetailTask;
        Assert.Equal("The server refused this stage change.", model.DetailMessage);
        Assert.Equal(StageId.Applied, model.DetailStage?.Value);
        Assert.Equal("Applied", model.Offers.Single().StageLabel);
        Assert.StartsWith("The server refused a change of \"A\"", model.Status, StringComparison.Ordinal);
        Assert.Empty(_queue.Changes);

        _client.Failure = new ApiRejectedException(null, "400");
        await model.RefreshCommand.ExecuteAsync(null);
        Assert.StartsWith("The server refused the request", model.Status, StringComparison.Ordinal);
        Assert.Single(model.Offers);
    }
}

public sealed class LocalAccountDataTests
{
    private readonly MemoryOfferStore _offers = new();
    private readonly MemorySettingsStore _settings = new();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private void Seed()
    {
        _offers.Stages.AddRange(OfferData.Stages);
        var offer = OfferData.Detail(OfferData.Summary("A", "Acme"));
        _offers.Offers[offer.Summary.Id] = offer;
    }

    [Fact]
    public async Task Keeps_the_local_copy_for_the_same_account()
    {
        var data = TestSync.Accounts(_offers, new MemoryPendingChanges(), _settings);
        await data.UseAsync(new Account("ada@example.com", null, SignInMethod.Development), Ct);
        Seed();

        await data.UseAsync(new Account("ADA@example.com ", "Ada", SignInMethod.Development), Ct);

        Assert.Single(_offers.Offers);
    }

    [Fact]
    public async Task Clears_the_local_copy_for_another_account()
    {
        var data = TestSync.Accounts(_offers, new MemoryPendingChanges(), _settings);
        await data.UseAsync(new Account("ada@example.com", null, SignInMethod.Development), Ct);
        Seed();

        await data.UseAsync(new Account("bob@example.com", null, SignInMethod.Development), Ct);

        Assert.Empty(_offers.Offers);
        Assert.Empty(_offers.Stages);
    }

    [Fact]
    public async Task Clears_a_copy_of_unknown_origin_and_forgets_everything_on_sign_out()
    {
        Seed();
        var data = TestSync.Accounts(_offers, new MemoryPendingChanges(), _settings);

        await data.UseAsync(new Account("ada@example.com", null, SignInMethod.Microsoft), Ct);
        Assert.Empty(_offers.Offers);

        Seed();
        await data.ForgetAsync(Ct);
        Assert.Empty(_offers.Offers);
        Assert.Empty(_settings.Values);
    }

    [Fact]
    public async Task A_sign_in_with_another_account_clears_the_copy_before_the_app_opens()
    {
        var data = TestSync.Accounts(_offers, new MemoryPendingChanges(), _settings);
        await data.UseAsync(new Account("ada@example.com", null, SignInMethod.Development), Ct);
        Seed();
        var navigator = new FakeNavigator();
        var model = new SignInViewModel(new FakeAuth(), navigator, data) { Email = "bob@example.com" };

        await model.SignInForDevelopmentCommand.ExecuteAsync(null);

        Assert.Empty(_offers.Offers);
        Assert.Equal(["main"], navigator.Visits);
    }

    [Fact]
    public async Task Signing_out_on_purpose_leaves_nothing_on_this_computer()
    {
        var data = TestSync.Accounts(_offers, new MemoryPendingChanges(), _settings);
        await data.UseAsync(new Account("ada@example.com", null, SignInMethod.Development), Ct);
        Seed();
        var auth = new FakeAuth { Current = new Account("ada@example.com", null, SignInMethod.Development) };
        var model = new StartViewModel(new FakeUsers(), auth, new FakeNavigator(), new FakeNetwork(), data);

        await model.SignOutCommand.ExecuteAsync(null);

        Assert.Empty(_offers.Offers);
        Assert.Null(auth.Current);
    }

    [Fact]
    public void Keys_an_account_by_method_and_address()
    {
        Assert.Equal("Development:ADA@EXAMPLE.COM", LocalAccountData.Key(new Account(" ada@example.com", null, SignInMethod.Development)));
        Assert.NotEqual(
            LocalAccountData.Key(new Account("ada@example.com", null, SignInMethod.Development)),
            LocalAccountData.Key(new Account("ada@example.com", null, SignInMethod.Microsoft)));
    }
}
