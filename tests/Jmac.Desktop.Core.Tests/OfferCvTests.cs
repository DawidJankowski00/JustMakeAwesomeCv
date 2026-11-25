using Jmac.Desktop.Core.Accounts;
using Jmac.Desktop.Core.Cvs;
using Jmac.Desktop.Core.Offers;
using Jmac.Desktop.Core.Sync;
using Jmac.Desktop.Core.Users;
using Jmac.Desktop.Core.ViewModels;

namespace Jmac.Desktop.Core.Tests;

/// <summary>The saved CV an offer goes with: the choices, the sync and the two screens.</summary>
public sealed class OfferCvChoiceTests : IDisposable
{
    private readonly UiCulture _culture = new("en-US");

    public void Dispose() => _culture.Dispose();

    [Fact]
    public void Lists_the_cvs_of_the_offer_first_then_the_main_one_in_its_language()
    {
        var offer = Guid.CreateVersion7();
        CvSummary[] cvs =
        [
            OfferCvData.Cv("Main EN", main: true),
            OfferCvData.Cv("Main PL", main: true, language: "pl"),
            OfferCvData.Cv("Other"),
            OfferCvData.Cv("Tailored", offer: offer, version: 3),
            OfferCvData.Cv("For another", offer: Guid.CreateVersion7()),
        ];

        var choices = OfferCvs.Choices(cvs, offer, "pl");

        Assert.Equal(
            [
                "Tailored, version 3 (EN), made for this offer",
                "Main PL, version 1 (PL)",
                "Main EN, version 1 (EN)",
                "Other, version 1 (EN)",
                "For another, version 1 (EN)",
            ],
            choices.Select(c => c.Text));
        Assert.Equal(new OfferCv(cvs[3].Id, 3, "Tailored v3"), choices[0].Cv);
        Assert.Equal("Main EN, version 1 (EN)", OfferCvs.Choices(cvs, null, null)[0].Text);
    }
}

/// <summary>The sync of a chosen CV against the in-memory server.</summary>
public sealed class OfferCvSyncTests : IDisposable
{
    private readonly FakeServer _server = new();
    private readonly Device _device;

    public OfferCvSyncTests() => _device = new Device(_server);

    public void Dispose() => _device.Dispose();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private OfferCv Cv(string label = "Backend CV v2")
    {
        var cv = new OfferCv(Guid.CreateVersion7(), 2, label);
        _server.Cvs.Add(cv.CvId);
        return cv;
    }

    private async Task<Guid> SyncedOfferAsync()
    {
        var offer = _server.Create(new NewOffer(null, "Developer", "Acme", null, WorkMode.Remote, null, StageId.Applied), Guid.NewGuid());
        await _device.Sync.SyncAsync(Ct);
        return offer.Summary.Id;
    }

    [Fact]
    public async Task A_cv_chosen_offline_shows_at_once_and_is_sent_with_its_pdf_later()
    {
        var id = await SyncedOfferAsync();
        var cv = Cv();
        _device.Network.IsOnline = false;

        var local = await _device.Sync.SetCvLocallyAsync(id, cv, Ct);

        Assert.Equal("Backend CV v2", local.CvLabel);
        Assert.Equal("Backend CV v2", _device.Store.Offers[id].CvLabel);
        Assert.Equal(1, (await _device.Sync.SyncAsync(Ct)).Waiting);
        Assert.Null(_server.Get(id).CvLabel);

        _device.Network.IsOnline = true;
        var synced = await _device.Sync.SyncAsync(Ct);

        Assert.Equal(new SyncResult(SyncOutcome.Synced, 0, []), synced with { Problems = [] });
        Assert.Empty(synced.Problems);
        Assert.Equal("Backend CV v2", _server.Get(id).CvLabel);
        Assert.Equal((id, "Backend CV v2"), Assert.Single(_server.CvPdfs));
        Assert.Equal(_server.Get(id).ETag, _device.Store.Offers[id].ETag);
    }

    [Fact]
    public async Task A_cv_chosen_for_an_offer_added_here_is_sent_after_the_offer()
    {
        _device.Network.IsOnline = false;
        var created = await _device.Sync.CreateLocallyAsync(
            new NewOffer(null, "Developer", "Acme", null, WorkMode.Remote, null, StageId.Applied), Guid.CreateVersion7(), Ct);
        await _device.Sync.SetCvLocallyAsync(created.Summary.Id, Cv(), Ct);
        _device.Network.IsOnline = true;

        await _device.Sync.SyncAsync(Ct);

        Assert.Equal("Backend CV v2", _server.Get(created.Summary.Id).CvLabel);
        Assert.Single(_server.CvPdfs);
        Assert.Empty(_device.Queue.Changes);
    }

    [Fact]
    public async Task A_deleted_cv_never_stops_the_offer_added_with_it_or_the_changes_after_it()
    {
        _device.Network.IsOnline = false;
        var created = await _device.Sync.CreateLocallyAsync(
            new NewOffer(null, "Developer", "Acme", null, WorkMode.Remote, null, StageId.Applied), Guid.CreateVersion7(), Ct);
        var id = created.Summary.Id;
        await _device.Sync.SetCvLocallyAsync(id, new OfferCv(Guid.CreateVersion7(), 1, "Deleted CV v1"), Ct);
        await _device.Sync.ChangeStageLocallyAsync(id, StageId.HrContact, Ct);
        _device.Network.IsOnline = true;

        var result = await _device.Sync.SyncAsync(Ct);

        Assert.Equal(new SyncProblem(SyncProblemKind.Refused, id, "Developer"), Assert.Single(result.Problems));
        Assert.Equal(StageId.HrContact, _server.Get(id).Summary.Stage);
        Assert.Empty(_server.CvPdfs);
        Assert.Empty(_device.Queue.Changes);

        // The local copy follows the server again.
        Assert.Equal(StageId.HrContact, _device.Store.Offers[id].Summary.Stage);
        Assert.Null(_device.Store.Offers[id].CvLabel);
    }

    [Fact]
    public async Task A_choice_is_made_on_the_latest_version_when_the_offer_changed_elsewhere()
    {
        var id = await SyncedOfferAsync();
        _server.ChangeStage(id, StageId.FinalStage, _server.Get(id).ETag!);

        await _device.Sync.SetCvLocallyAsync(id, Cv(), Ct);
        var result = await _device.Sync.SyncAsync(Ct);

        Assert.Empty(result.Problems);
        Assert.Equal((StageId.FinalStage, "Backend CV v2"), (_server.Get(id).Summary.Stage, _server.Get(id).CvLabel));
        Assert.Equal(StageId.FinalStage, _device.Store.Offers[id].Summary.Stage);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_pdf_that_cannot_be_made_is_reported_and_holds_nothing_up(bool unavailable)
    {
        var id = await SyncedOfferAsync();
        await _device.Sync.SetCvLocallyAsync(id, Cv(), Ct);
        await _device.Sync.ChangeStageLocallyAsync(id, StageId.HrContact, Ct);
        var link = new PdfRefusingLink(
            _device.Link, unavailable ? new ApiUnavailableException("503") : new ApiRejectedException("cv_version_gone", "409"));
        using var sync = new OfferSync(_device.Store, _device.Queue, link, _device.Link, _device.Settings, _device.Network, TimeProvider.System);

        var result = await sync.SyncAsync(Ct);

        Assert.Equal(SyncOutcome.Synced, result.Outcome);
        Assert.Equal(new SyncProblem(SyncProblemKind.CvPdf, id, "Developer"), Assert.Single(result.Problems));
        Assert.Equal((StageId.HrContact, "Backend CV v2"), (_server.Get(id).Summary.Stage, _server.Get(id).CvLabel));
        Assert.Empty(_device.Queue.Changes);
    }

    [Fact]
    public async Task Clearing_the_cv_makes_no_pdf()
    {
        var id = await SyncedOfferAsync();
        await _device.Sync.SetCvLocallyAsync(id, Cv(), Ct);
        await _device.Sync.SyncAsync(Ct);

        await _device.Sync.SetCvLocallyAsync(id, null, Ct);
        await _device.Sync.SyncAsync(Ct);

        Assert.Null(_server.Get(id).CvLabel);
        Assert.Null(_device.Store.Offers[id].CvLabel);
        Assert.Single(_server.CvPdfs);
    }

    [Fact]
    public async Task A_lost_answer_is_sent_again_and_the_pdf_follows_it()
    {
        var id = await SyncedOfferAsync();
        await _device.Sync.SetCvLocallyAsync(id, Cv(), Ct);
        _device.Link.Faults = call => call.StartsWith("cv:", StringComparison.Ordinal) ? Fault.LostAnswer : Fault.None;

        Assert.Equal(SyncOutcome.Unavailable, (await _device.Sync.SyncAsync(Ct)).Outcome);
        Assert.Empty(_server.CvPdfs);
        _device.Link.Faults = _ => Fault.None;
        Assert.Equal(SyncOutcome.Synced, (await _device.Sync.SyncAsync(Ct)).Outcome);

        Assert.Equal("Backend CV v2", _server.Get(id).CvLabel);
        Assert.Single(_server.CvPdfs);
        Assert.Empty(_device.Queue.Changes);
    }

    [Fact]
    public async Task An_offer_that_is_not_here_gets_no_cv()
    {
        await Assert.ThrowsAsync<OfferNotFoundException>(() => _device.Sync.SetCvLocallyAsync(Guid.CreateVersion7(), Cv(), Ct));
        Assert.Empty(_device.Queue.Changes);
    }

    /// <summary>Fails the PDF requests; passes the others on.</summary>
    private sealed class PdfRefusingLink(ServerLink link, Exception failure) : IOfferClient
    {
        public Task<IReadOnlyList<Stage>> GetStagesAsync(CancellationToken cancellationToken) => link.GetStagesAsync(cancellationToken);

        public Task<IReadOnlyList<OfferSummary>> GetOffersAsync(CancellationToken cancellationToken) => link.GetOffersAsync(cancellationToken);

        public Task<OfferDetail> GetOfferAsync(Guid id, CancellationToken cancellationToken) => link.GetOfferAsync(id, cancellationToken);

        public Task<OfferDetail> ChangeStageAsync(Guid id, StageId stage, string eTag, CancellationToken cancellationToken) =>
            link.ChangeStageAsync(id, stage, eTag, cancellationToken);

        public Task<OfferDetail> SetCvAsync(Guid id, OfferCv? cv, string eTag, CancellationToken cancellationToken) =>
            link.SetCvAsync(id, cv, eTag, cancellationToken);

        public Task AddCvPdfAsync(Guid id, CancellationToken cancellationToken) => Task.FromException(failure);

        public Task<OfferDetail> AppendNoteAsync(Guid id, string note, Guid idempotencyKey, CancellationToken cancellationToken) =>
            link.AppendNoteAsync(id, note, idempotencyKey, cancellationToken);

        public Task<Reminder> CreateReminderAsync(Reminder reminder, Guid idempotencyKey, CancellationToken cancellationToken) =>
            link.CreateReminderAsync(reminder, idempotencyKey, cancellationToken);

        public Task<Reminder> CompleteReminderAsync(Guid reminderId, Guid idempotencyKey, CancellationToken cancellationToken) =>
            link.CompleteReminderAsync(reminderId, idempotencyKey, cancellationToken);

        public Task<OfferDetail> CreateAsync(NewOffer offer, Guid idempotencyKey, CancellationToken cancellationToken) =>
            link.CreateAsync(offer, idempotencyKey, cancellationToken);

        public Task<DuplicateCheck> FindDuplicatesAsync(string? url, string? company, string? title, CancellationToken cancellationToken) =>
            link.FindDuplicatesAsync(url, company, title, cancellationToken);
    }
}

/// <summary>The CV in the new offer form and in the offer's details.</summary>
public sealed class OfferCvViewTests : IDisposable
{
    private readonly UiCulture _culture = new("en-US");
    private readonly MemoryOfferStore _store = new();
    private readonly FakeOfferClient _client = new();
    private readonly FakeCvClient _cvs = new();
    private readonly FakeNetwork _network = new();
    private readonly MemoryPendingChanges _queue = new();
    private readonly FakeNavigator _navigator = new();
    private readonly FakeAuth _auth = new() { Current = new Account("ada@example.com", "Ada", SignInMethod.Development) };

    public void Dispose() => _culture.Dispose();

    private OfferSync Sync() => TestSync.Create(_store, _queue, _client, _network);

    private OffersViewModel Offers() =>
        new(_store, Sync(), _queue, _client, _network, _navigator, _auth, new FakeShell(), new FakeOfferFiles(), TestSync.MainCvs(), cvs: _cvs);

    private NewOfferViewModel NewOffer()
    {
        var model = new NewOfferViewModel(_client, _store, Sync(), _network, _navigator, _auth, TimeProvider.System, cvs: _cvs);
        model.Reset();
        model.Title = "Developer";
        model.Company = "Acme";
        return model;
    }

    private async Task<OffersViewModel> WithSelectedAsync(OfferDetail offer)
    {
        _client.Offers[offer.Summary.Id] = offer;
        var model = Offers();
        await model.LoadCommand.ExecuteAsync(null);
        model.Selected = model.Offers.Single(o => o.Offer.Id == offer.Summary.Id);
        await model.DetailTask;
        return model;
    }

    private static OfferDetail Offer() => OfferData.Detail(OfferData.Summary("Developer", "Acme"));

    [Fact]
    public async Task The_details_offer_the_saved_cvs_and_use_the_picked_one()
    {
        var offer = Offer();
        _cvs.Cvs.Add(OfferCvData.Cv("Main CV", main: true));
        _cvs.Cvs.Add(OfferCvData.Cv("Tailored", offer: offer.Summary.Id, version: 3));
        var model = await WithSelectedAsync(offer);

        Assert.Equal("No CV chosen", model.Detail!.Cv);
        Assert.False(model.Detail.HasCv);
        Assert.Equal(["Tailored, version 3 (EN), made for this offer", "Main CV, version 1 (EN)"], model.CvChoices.Select(c => c.Text));
        Assert.False(model.UseCvCommand.CanExecute(null));

        model.CvChoice = model.CvChoices[0];
        Assert.True(model.UseCvCommand.CanExecute(null));
        await model.UseCvCommand.ExecuteAsync(null);

        Assert.Equal("Tailored v3", model.Detail.Cv);
        Assert.True(model.Detail.HasCv);
        Assert.Equal("CV saved; its PDF is in the CV folder.", model.CvMessage);
        Assert.Null(model.CvChoice);
        Assert.Contains($"cv:{offer.Summary.Id}:{_cvs.Cvs[1].Id}:3:\"v1\"", _client.Calls);
        Assert.Contains($"cvPdf:{offer.Summary.Id}", _client.Calls);
    }

    [Fact]
    public async Task The_cv_is_removed_and_its_files_stay()
    {
        var model = await WithSelectedAsync(Offer() with { CvLabel = "Old CV v1" });
        Assert.Equal("Old CV v1", model.Detail!.Cv);

        await model.RemoveCvCommand.ExecuteAsync(null);

        Assert.Equal("No CV chosen", model.Detail.Cv);
        Assert.Equal("CV removed. The files in the CV folder stay.", model.CvMessage);
        Assert.DoesNotContain(_client.Calls, c => c.StartsWith("cvPdf:", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Offline_the_choice_waits_on_this_computer()
    {
        var offer = Offer();
        _cvs.Cvs.Add(OfferCvData.Cv("Main CV"));
        var model = await WithSelectedAsync(offer);
        _network.IsOnline = false;

        model.CvChoice = model.CvChoices[0];
        await model.UseCvCommand.ExecuteAsync(null);

        Assert.Equal("Main CV v1", model.Detail!.Cv);
        Assert.Equal("CV saved on this computer; it and its PDF wait to be sent.", model.CvMessage);
        Assert.Equal(PendingKind.SetCv, Assert.Single(_queue.Changes).Kind);
    }

    [Fact]
    public async Task Says_that_the_cv_is_gone_or_that_its_pdf_could_not_be_made()
    {
        var offer = Offer();
        _cvs.Cvs.Add(OfferCvData.Cv("Main CV"));
        var model = await WithSelectedAsync(offer);

        _client.CvFailure = new ApiRejectedException("cv_version_invalid", "400");
        model.CvChoice = model.CvChoices[0];
        await model.UseCvCommand.ExecuteAsync(null);
        Assert.Equal("This CV no longer exists. Choose another one.", model.CvMessage);
        Assert.Equal("No CV chosen", model.Detail!.Cv);

        _client.CvPdfFailure = new ApiUnavailableException("503");
        model.CvChoice = model.CvChoices[0];
        await model.UseCvCommand.ExecuteAsync(null);
        Assert.Equal("CV saved, but its PDF could not be made. Choose it again later to try once more.", model.CvMessage);
        Assert.Equal("Main CV v1", model.Detail.Cv);
        Assert.Equal("The PDF of the CV for \"Developer\" could not be made. Choose the CV again later to try once more.", model.Status);
    }

    [Fact]
    public async Task The_details_work_without_the_list_of_cvs()
    {
        _cvs.Failure = new ApiUnavailableException("down");

        var model = await WithSelectedAsync(Offer());

        Assert.Equal("Your CVs could not be loaded.", model.CvMessage);
        Assert.Empty(model.CvChoices);
        Assert.Equal("Developer", model.Detail!.Offer.Title);
    }

    [Fact]
    public async Task A_new_offer_is_saved_with_the_chosen_cv()
    {
        _cvs.Cvs.Add(OfferCvData.Cv("Main CV", version: 4));
        using var model = NewOffer();
        await model.LoadCvsCommand.ExecuteAsync(null);
        Assert.Equal(["No CV chosen", "Main CV, version 4 (EN)"], model.Cvs.Select(c => c.Text));

        model.Cv = model.Cvs[1];
        await model.SaveCommand.ExecuteAsync(null);

        var saved = Assert.Single(_store.Offers.Values);
        Assert.Equal("Main CV v4", saved.CvLabel);
        var change = Assert.Single(_queue.Changes);
        Assert.Equal((PendingKind.SetCv, saved.Summary.Id, new OfferCv(_cvs.Cvs[0].Id, 4, "Main CV v4")), (change.Kind, change.OfferId, change.Cv));
        Assert.Equal([$"offers:{saved.Summary.Id}"], _navigator.Visits);

        // The next form starts without a CV.
        Assert.Null(model.Cv.Cv);
    }

    [Fact]
    public async Task Offline_the_offer_and_its_cv_wait_in_order()
    {
        _cvs.Cvs.Add(OfferCvData.Cv("Main CV"));
        using var model = NewOffer();
        await model.LoadCvsCommand.ExecuteAsync(null);
        model.Cv = model.Cvs[1];
        _network.IsOnline = false;

        await model.SaveCommand.ExecuteAsync(null);

        Assert.Equal([PendingKind.CreateOffer, PendingKind.SetCv], _queue.Changes.Select(c => c.Kind));
        Assert.Single(_queue.Changes.Select(c => c.OfferId).Distinct());
    }

    [Fact]
    public async Task An_offer_can_be_added_without_a_cv_also_when_the_list_cannot_be_read()
    {
        _cvs.Failure = new ApiUnavailableException("down");
        using var model = NewOffer();
        await model.LoadCvsCommand.ExecuteAsync(null);
        Assert.Equal("Your CVs could not be loaded.", model.CvMessage);

        await model.SaveCommand.ExecuteAsync(null);

        Assert.Single(_store.Offers);
        Assert.Empty(_queue.Changes);
    }

    [Fact]
    public async Task Reading_the_cvs_again_keeps_the_choice()
    {
        _cvs.Cvs.Add(OfferCvData.Cv("Main CV"));
        using var model = NewOffer();
        await model.LoadCvsCommand.ExecuteAsync(null);
        model.Cv = model.Cvs[1];
        _cvs.Cvs.Insert(0, OfferCvData.Cv("Newer CV"));

        await model.LoadCvsCommand.ExecuteAsync(null);

        Assert.Equal("Main CV v1", model.Cv.Cv!.Label);
    }
}

internal static class OfferCvData
{
    public static CvSummary Cv(string name, bool main = false, string language = "en", Guid? offer = null, int version = 1) =>
        new(Guid.CreateVersion7(), name, language, main, version, offer, DateTimeOffset.UnixEpoch);
}
