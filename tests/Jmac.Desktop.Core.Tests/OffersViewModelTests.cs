using Jmac.Desktop.Core.Accounts;
using Jmac.Desktop.Core.Offers;
using Jmac.Desktop.Core.Users;
using Jmac.Desktop.Core.ViewModels;

namespace Jmac.Desktop.Core.Tests;

public sealed class OffersViewModelTests : IDisposable
{
    private readonly UiCulture _culture = new("en-US");
    private readonly MemoryOfferStore _store = new();
    private readonly FakeOfferClient _client = new();
    private readonly FakeNetwork _network = new();
    private readonly MemoryPendingChanges _queue = new();
    private readonly FakeOfferFiles _files = new();
    private readonly FakeNavigator _navigator = new();
    private readonly FakeAuth _auth = new() { Current = new Account("ada@example.com", "Ada", SignInMethod.Development) };
    private readonly FakeShell _shell = new();

    public void Dispose() => _culture.Dispose();

    private OffersViewModel Create() =>
        new(_store, TestSync.Create(_store, _queue, _client, _network), _queue, _client, _network, _navigator, _auth, _shell, _files, TestSync.MainCvs());

    private OfferDetail ServerOffer(string title, string company, StageId stage = StageId.Applied, DateTimeOffset? applied = null, string? location = null)
    {
        var offer = OfferData.Detail(OfferData.Summary(title, company, stage, applied, location));
        _client.Offers[offer.Summary.Id] = offer;
        return offer;
    }

    [Fact]
    public async Task Shows_the_offers_from_the_server_and_keeps_them_on_this_computer()
    {
        ServerOffer(".NET Developer", "Acme");
        ServerOffer("Tester", "Beta", StageId.Rejected);
        var model = Create();

        await model.LoadCommand.ExecuteAsync(null);

        Assert.Equal(2, model.Offers.Count);
        Assert.Equal("2 of 2 offers", model.CountText);
        Assert.Equal(2, _store.Offers.Count);
        Assert.Contains(model.Offers, row => row.StageLabel == "Rejected" && row.StageColor == "#dc2626");
        Assert.Null(model.Status);
    }

    [Fact]
    public async Task Works_offline_with_the_offers_saved_on_this_computer()
    {
        _network.IsOnline = false;
        _store.Stages.AddRange(OfferData.Stages);
        var saved = OfferData.Detail(OfferData.Summary("Python Developer", "Gamma"));
        _store.Offers[saved.Summary.Id] = saved;
        var model = Create();

        await model.LoadCommand.ExecuteAsync(null);

        Assert.Equal("Python Developer", Assert.Single(model.Offers).Title);
        Assert.Equal("Offline: showing the offers saved on this computer.", model.Status);
        Assert.Empty(_client.Calls);
    }

    [Fact]
    public async Task Keeps_the_local_copy_when_the_server_cannot_be_reached()
    {
        _store.Stages.AddRange(OfferData.Stages);
        var saved = OfferData.Detail(OfferData.Summary("Python Developer", "Gamma"));
        _store.Offers[saved.Summary.Id] = saved;
        _client.Failure = new ApiUnavailableException("down");
        var model = Create();

        await model.LoadCommand.ExecuteAsync(null);

        Assert.Single(model.Offers);
        Assert.StartsWith("The server cannot be reached", model.Status, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Searches_regardless_of_case_also_in_polish_letters()
    {
        ServerOffer("Programista", "Firma", location: "Łódź");
        ServerOffer("Tester", "Beta", location: "Gdańsk");
        var model = Create();
        await model.LoadCommand.ExecuteAsync(null);

        model.Search = "łÓDŹ";

        Assert.Equal("Programista", Assert.Single(model.Offers).Title);
        Assert.Equal("1 of 2 offers", model.CountText);

        model.Search = "BETA";
        Assert.Equal("Tester", Assert.Single(model.Offers).Title);

        // Without diacritics, whatever the system language (the same rule as the API's search): Polish
        // collation treats ł and ń as letters of their own, so a culture-aware comparison would miss these.
        var culture = System.Globalization.CultureInfo.CurrentCulture;
        System.Globalization.CultureInfo.CurrentCulture = new System.Globalization.CultureInfo("pl-PL");
        try
        {
            model.Search = "lodz";
            Assert.Equal("Programista", Assert.Single(model.Offers).Title);
            model.Search = "gdansk";
            Assert.Equal("Tester", Assert.Single(model.Offers).Title);
        }
        finally
        {
            System.Globalization.CultureInfo.CurrentCulture = culture;
        }
    }

    [Fact]
    public async Task Filters_by_stage_work_mode_and_offers_in_progress()
    {
        ServerOffer("A", "Acme", StageId.Applied);
        ServerOffer("B", "Acme", StageId.TechnicalInterview);
        ServerOffer("C", "Acme", StageId.Rejected);
        ServerOffer("D", "Acme", StageId.Saved);
        var model = Create();
        await model.LoadCommand.ExecuteAsync(null);

        // In progress: from HR contact to a job offer (not saved, applied, rejected or withdrawn).
        model.InProgressOnly = true;
        Assert.Equal("B", Assert.Single(model.Offers).Title);

        model.InProgressOnly = false;
        model.StageFilter = model.StageFilters.Single(f => f.Value == StageId.Rejected);
        Assert.Equal("C", Assert.Single(model.Offers).Title);

        model.StageFilter = model.StageFilters[0];
        model.WorkModeFilter = model.WorkModeFilters.Single(f => f.Value == WorkMode.Hybrid);
        Assert.Empty(model.Offers);
        Assert.Equal("All stages", model.StageFilters[0].Label);
    }

    [Fact]
    public async Task Sorts_by_a_column_and_reverses_on_the_second_click()
    {
        ServerOffer("Beta role", "Zeta", StageId.Rejected, DateTimeOffset.Parse("2026-11-03T10:00:00Z", System.Globalization.CultureInfo.InvariantCulture));
        ServerOffer("alpha role", "Acme", StageId.TechnicalInterview, DateTimeOffset.Parse("2026-11-01T10:00:00Z", System.Globalization.CultureInfo.InvariantCulture));
        ServerOffer("Ćwierć etatu", "Mid", StageId.Saved, DateTimeOffset.Parse("2026-11-02T10:00:00Z", System.Globalization.CultureInfo.InvariantCulture));
        var model = Create();
        await model.LoadCommand.ExecuteAsync(null);

        // Newest application first by default.
        Assert.Equal(["Beta role", "Ćwierć etatu", "alpha role"], model.Offers.Select(o => o.Title));

        model.SortCommand.Execute(OfferSort.Title);
        Assert.Equal(["alpha role", "Beta role", "Ćwierć etatu"], model.Offers.Select(o => o.Title));

        model.SortCommand.Execute(OfferSort.Title);
        Assert.Equal(["Ćwierć etatu", "Beta role", "alpha role"], model.Offers.Select(o => o.Title));

        // By the stages' order: rejected and withdrawn first, then the pipeline.
        model.SortCommand.Execute(OfferSort.Stage);
        Assert.Equal(["Beta role", "Ćwierć etatu", "alpha role"], model.Offers.Select(o => o.Title));
    }

    [Fact]
    public async Task Shows_the_latest_details_of_the_selected_offer_and_keeps_them_for_offline_use()
    {
        var offer = ServerOffer(".NET Developer", "Acme");
        _client.Offers[offer.Summary.Id] = offer with { DescriptionText = "Pełny opis", Notes = "Zadzwonić" };
        var model = Create();
        await model.LoadCommand.ExecuteAsync(null);

        model.Selected = model.Offers.Single();
        await model.DetailTask;

        Assert.Equal("Pełny opis", model.Detail?.Detail.DescriptionText);
        Assert.Equal("Remote", model.Detail?.WorkMode);
        Assert.Equal(StageId.Applied, model.DetailStage?.Value);
        Assert.Equal("Zadzwonić", _store.Offers[offer.Summary.Id].Notes);
    }

    [Fact]
    public async Task Changes_the_stage_on_the_server_with_the_version_it_was_read_in()
    {
        var offer = ServerOffer(".NET Developer", "Acme");
        var model = Create();
        await model.LoadCommand.ExecuteAsync(null);
        model.Selected = model.Offers.Single();
        await model.DetailTask;

        model.DetailStage = model.Stages.Single(s => s.Value == StageId.TechnicalInterview);
        await model.DetailTask;

        Assert.Contains($"stage:{offer.Summary.Id}:TechnicalInterview:\"v1\"", _client.Calls);
        Assert.Equal("Stage changed.", model.DetailMessage);
        Assert.Equal("Technical interview", model.Offers.Single().StageLabel);
        Assert.Equal(StageId.TechnicalInterview, _store.Offers[offer.Summary.Id].Summary.Stage);
        Assert.Same(model.Offers.Single(), model.Selected);
    }

    [Fact]
    public async Task The_later_stage_change_wins_over_one_made_on_another_device()
    {
        var offer = ServerOffer(".NET Developer", "Acme");
        var model = Create();
        await model.LoadCommand.ExecuteAsync(null);
        model.Selected = model.Offers.Single();
        await model.DetailTask;
        _client.StageFailure = new OfferChangedException();

        model.DetailStage = model.Stages.Single(s => s.Value == StageId.Rejected);
        await model.DetailTask;

        // Refused on the old version, read again and sent on the latest one.
        Assert.Equal(2, _client.Calls.Count(c => c.StartsWith($"stage:{offer.Summary.Id}:Rejected:", StringComparison.Ordinal)));
        Assert.Equal("Stage changed.", model.DetailMessage);
        Assert.Equal(StageId.Rejected, model.DetailStage?.Value);
        Assert.Equal(StageId.Rejected, _client.Offers[offer.Summary.Id].Summary.Stage);
        Assert.Empty(_queue.Changes);
    }

    [Fact]
    public async Task Changes_the_stage_offline_and_sends_it_when_the_server_is_back()
    {
        var offer = ServerOffer(".NET Developer", "Acme");
        var model = Create();
        await model.LoadCommand.ExecuteAsync(null);
        model.Selected = model.Offers.Single();
        await model.DetailTask;
        _network.IsOnline = false;

        model.DetailStage = model.Stages.Single(s => s.Value == StageId.Rejected);
        await model.DetailTask;

        Assert.StartsWith("Saved on this computer", model.DetailMessage, StringComparison.Ordinal);
        Assert.Equal(StageId.Rejected, model.DetailStage?.Value);
        Assert.True(model.Offers.Single().Waiting);
        Assert.Equal("Offline: changes waiting to be sent: 1.", model.Status);
        Assert.DoesNotContain(_client.Calls, c => c.StartsWith("stage:", StringComparison.Ordinal));

        _network.IsOnline = true;
        await model.RefreshCommand.ExecuteAsync(null);

        Assert.Contains($"stage:{offer.Summary.Id}:Rejected:\"v1\"", _client.Calls);
        Assert.False(model.Offers.Single().Waiting);
        Assert.Equal("Rejected", model.Offers.Single().StageLabel);
        Assert.Null(model.Status);
    }

    [Fact]
    public async Task Drops_an_offer_deleted_on_another_device()
    {
        var offer = ServerOffer(".NET Developer", "Acme");
        var model = Create();
        await model.LoadCommand.ExecuteAsync(null);
        _client.Offers.Remove(offer.Summary.Id);

        model.Selected = model.Offers.Single();
        await model.DetailTask;

        Assert.Equal("This offer was deleted on another device.", model.Status);
        Assert.Null(model.Detail);
        Assert.Empty(model.Offers);
        Assert.Empty(_store.Offers);
    }

    [Fact]
    public async Task Sends_the_user_to_sign_in_when_the_session_has_ended()
    {
        _client.Failure = new SessionExpiredException("401");
        var model = Create();

        await model.LoadCommand.ExecuteAsync(null);

        Assert.Equal(["sign-out"], _auth.Calls);
        Assert.Equal(["sign-in"], _navigator.Visits);
    }

    [Fact]
    public async Task Selects_a_new_offer_once_the_list_shows_it()
    {
        var offer = ServerOffer(".NET Developer", "Acme");
        var model = Create();

        model.SelectWhenShown(offer.Summary.Id);
        await model.LoadCommand.ExecuteAsync(null);
        await model.DetailTask;

        Assert.Equal(offer.Summary.Id, model.Selected?.Offer.Id);
        Assert.NotNull(model.Detail);
    }

    [Fact]
    public async Task Opens_and_copies_the_offer_link()
    {
        var offer = ServerOffer(".NET Developer", "Acme");
        _client.Offers[offer.Summary.Id] = offer with { Summary = offer.Summary with { SourceUrl = "https://justjoin.it/job-offer/acme-net" } };
        var model = Create();
        await model.LoadCommand.ExecuteAsync(null);
        model.Selected = model.Offers.Single();
        await model.DetailTask;

        await model.OpenLinkCommand.ExecuteAsync(null);
        await model.CopyLinkCommand.ExecuteAsync(null);

        Assert.Equal(["open:https://justjoin.it/job-offer/acme-net", "copy:https://justjoin.it/job-offer/acme-net"], _shell.Calls);
        Assert.Equal("Link copied.", model.DetailMessage);
    }

    [Fact]
    public async Task Names_each_row_for_screen_readers()
    {
        ServerOffer(".NET Developer", "Acme", StageId.Rejected, location: "Gdańsk");
        ServerOffer("Tester", "Beta");
        var model = Create();

        await model.LoadCommand.ExecuteAsync(null);

        Assert.Contains(".NET Developer, Acme, Gdańsk, Rejected, 11/1/2026", model.Offers.Select(o => o.AccessibleName));
        Assert.Contains("Tester, Beta, Applied, 11/1/2026", model.Offers.Select(o => o.AccessibleName));
    }

    [Fact]
    public async Task Opens_the_new_offer_form()
    {
        await Create().NewOfferCommand.ExecuteAsync(null);

        Assert.Equal(["new-offer"], _navigator.Visits);
    }

    [Theory]
    [InlineData(12000, 18000, "PLN", SalaryPeriod.Month, "12,000 – 18,000 PLN / month")]
    [InlineData(100, 100, "EUR", SalaryPeriod.Hour, "100 EUR / hour")]
    [InlineData(9000, null, "PLN", null, "from 9,000 PLN")]
    [InlineData(null, null, null, null, null)]
    public void Formats_salaries(int? min, int? max, string? currency, SalaryPeriod? period, string? expected)
    {
        var offer = OfferData.Summary("A", "B") with { SalaryMin = (decimal?)min, SalaryMax = (decimal?)max, SalaryCurrency = currency, SalaryPeriod = period };

        Assert.Equal(expected, OfferFormat.Salary(offer));
    }
}
