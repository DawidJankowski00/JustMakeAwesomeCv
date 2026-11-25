using Jmac.Desktop.Core.Accounts;
using Jmac.Desktop.Core.Offers;
using Jmac.Desktop.Core.Sync;
using Jmac.Desktop.Core.Users;
using Jmac.Desktop.Core.ViewModels;
using Microsoft.Extensions.Time.Testing;

namespace Jmac.Desktop.Core.Tests;

public sealed class NewOfferViewModelTests : IDisposable
{
    private readonly UiCulture _culture = new("en-US");
    private readonly FakeOfferClient _client = new();
    private readonly MemoryOfferStore _store = new();
    private readonly FakeNavigator _navigator = new();
    private readonly FakeAuth _auth = new() { Current = new Account("ada@example.com", null, SignInMethod.Development) };
    private readonly FakeTimeProvider _time = new();
    private readonly FakeNetwork _network = new();
    private readonly MemoryPendingChanges _queue = new();
    private readonly NewOfferViewModel _model;

    public NewOfferViewModelTests()
    {
        _model = new NewOfferViewModel(_client, _store, TestSync.Create(_store, _queue, _client, _network, time: _time), _network, _navigator, _auth, _time);
        _model.Reset();
    }

    public void Dispose()
    {
        _model.Dispose();
        _culture.Dispose();
    }

    private string[] CreateCalls => [.. _client.Calls.Where(c => c.StartsWith("create:", StringComparison.Ordinal))];

    [Theory]
    [InlineData("", "Acme", "", "Enter the position and the company.")]
    [InlineData("Developer", " ", "", "Enter the position and the company.")]
    [InlineData("Developer", "Acme", "justjoin.it/offer", "Enter the offer link as an http or https address, or leave it empty.")]
    [InlineData("Developer", "Acme", "ftp://example.com/offer", "Enter the offer link as an http or https address, or leave it empty.")]
    public async Task Checks_the_form_before_saving(string title, string company, string url, string error)
    {
        _model.Title = title;
        _model.Company = company;
        _model.Url = url;

        await _model.SaveCommand.ExecuteAsync(null);

        Assert.Equal(error, _model.Error);
        Assert.Empty(CreateCalls);
    }

    [Fact]
    public async Task Refuses_names_longer_than_the_api_accepts()
    {
        _model.Title = new string('a', NewOfferViewModel.TitleMaxLength + 1);
        _model.Company = "Acme";

        await _model.SaveCommand.ExecuteAsync(null);

        Assert.StartsWith("A field is too long", _model.Error, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Saves_the_offer_keeps_it_on_this_computer_and_shows_it_in_the_list()
    {
        _model.Url = " https://justjoin.it/job-offer/acme-net ";
        _model.Title = " .NET Developer ";
        _model.Company = "Acme";
        _model.WorkMode = _model.WorkModes.Single(m => m.Value == WorkMode.Remote);
        _model.Stage = _model.Stages.Single(s => s.Value == StageId.Saved);

        await _model.SaveCommand.ExecuteAsync(null);

        var saved = Assert.Single(_client.Offers.Values).Summary;
        Assert.Equal(".NET Developer", saved.Title);
        Assert.Equal("https://justjoin.it/job-offer/acme-net", saved.SourceUrl);
        Assert.Equal(StageId.Saved, saved.Stage);
        Assert.True(_store.Offers.ContainsKey(saved.Id));
        Assert.Equal([$"offers:{saved.Id}"], _navigator.Visits);
        Assert.Equal(string.Empty, _model.Title);
    }

    [Fact]
    public async Task Retries_with_the_same_key_and_uses_a_new_one_after_a_change()
    {
        _model.Title = "Developer";
        _model.Company = "Acme";
        _client.CreateFailure = new ApiRejectedException("validation_failed", "400");

        await _model.SaveCommand.ExecuteAsync(null);
        await _model.SaveCommand.ExecuteAsync(null);
        _model.Location = "Gdańsk";
        await _model.SaveCommand.ExecuteAsync(null);

        Assert.Equal(3, CreateCalls.Length);
        Assert.Equal(CreateCalls[0], CreateCalls[1]);
        Assert.NotEqual(CreateCalls[1], CreateCalls[2]);
    }

    [Fact]
    public async Task Saves_on_this_computer_with_the_same_key_and_id_when_the_answer_is_lost()
    {
        _model.Title = "Developer";
        _model.Company = "Acme";
        _client.CreateFailure = new ApiUnavailableException("down");

        await _model.SaveCommand.ExecuteAsync(null);

        // The server may have saved it: the queued copy is the same attempt, so sending it cannot add a second one.
        var queued = Assert.Single(_queue.Changes);
        Assert.Equal(PendingKind.CreateOffer, queued.Kind);
        Assert.Equal($"create:{queued.IdempotencyKey}:{queued.OfferId}", Assert.Single(CreateCalls));
        Assert.Equal(queued.OfferId, queued.Offer?.Id);
        Assert.Null(_model.Error);
        Assert.Equal(queued.OfferId, Assert.Single(_store.Offers.Keys));
        Assert.Equal([$"offers:{queued.OfferId}"], _navigator.Visits);
    }

    [Fact]
    public async Task Saves_offline_on_this_computer_and_refuses_a_posting_saved_here_already()
    {
        _network.IsOnline = false;
        _model.Url = "https://justjoin.it/job-offer/acme-net?utm_source=x";
        _model.Title = ".NET Developer";
        _model.Company = "Acme";

        await _model.SaveCommand.ExecuteAsync(null);

        var queued = Assert.Single(_queue.Changes);
        Assert.Equal(OfferSource.JustJoinIt, _store.Offers[queued.OfferId].Summary.Source);
        Assert.Null(_store.Offers[queued.OfferId].ETag);
        Assert.Empty(_client.Calls);

        _model.Url = "https://JUSTJOIN.IT/job-offer/acme-net/";
        _model.Title = "Another title";
        _model.Company = "Acme";
        await _model.SaveCommand.ExecuteAsync(null);

        Assert.Equal("This offer is already saved.", _model.Error);
        Assert.Equal(queued.OfferId, _model.Exact?.Id);
        Assert.Single(_queue.Changes);
    }

    [Fact]
    public async Task Points_to_the_saved_offer_when_the_posting_is_already_saved()
    {
        var existing = Guid.CreateVersion7();
        _model.Title = "Developer";
        _model.Company = "Acme";
        _client.CreateFailure = new DuplicateOfferException(existing);

        await _model.SaveCommand.ExecuteAsync(null);
        await _model.OpenCommand.ExecuteAsync(_model.Exact!);

        Assert.Equal("This offer is already saved.", _model.Error);
        Assert.Equal([$"offers:{existing}"], _navigator.Visits);
    }

    [Fact]
    public async Task Looks_for_saved_offers_after_a_pause_in_typing()
    {
        var exact = OfferData.Summary(".NET Developer", "Acme");
        var similar = OfferData.Summary(".NET Engineer", "Acme");
        _client.Duplicates = new DuplicateCheck(exact, [new SimilarOffer(similar, 0.8)]);

        _model.Url = "https://justjoin.it/job-offer/acme-net";
        var first = _model.DuplicateTask;
        _model.Company = "Acme";
        _model.Title = ".NET Developer";
        Assert.Empty(_client.Calls);

        _time.Advance(NewOfferViewModel.DuplicateCheckDelay);
        await first;
        await _model.DuplicateTask;

        // Only the last keystroke's check reached the API.
        Assert.Equal(["duplicates:https://justjoin.it/job-offer/acme-net|Acme|.NET Developer"], _client.Calls);
        Assert.StartsWith("Already saved: .NET Developer — Acme", _model.Exact?.Text, StringComparison.Ordinal);
        Assert.True(_model.HasSimilar);
        Assert.StartsWith(".NET Engineer — Acme", Assert.Single(_model.Similar).Text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Does_not_look_for_duplicates_without_a_link_or_both_names()
    {
        _model.Url = "not a link";
        _model.Company = "Acme";
        _time.Advance(NewOfferViewModel.DuplicateCheckDelay);
        await _model.DuplicateTask;

        Assert.Empty(_client.Calls);
        Assert.False(_model.HasExact);
    }

    [Theory]
    [InlineData("location")]
    [InlineData("description")]
    [InlineData("url")]
    public async Task Refuses_every_field_longer_than_the_api_accepts(string field)
    {
        _model.Title = "Developer";
        _model.Company = "Acme";
        switch (field)
        {
            case "location":
                _model.Location = new string('a', NewOfferViewModel.LocationMaxLength + 1);
                break;
            case "description":
                _model.Description = new string('a', NewOfferViewModel.DescriptionMaxLength + 1);
                break;
            default:
                _model.Url = "https://example.com/" + new string('a', NewOfferViewModel.UrlMaxLength);
                break;
        }

        await _model.SaveCommand.ExecuteAsync(null);

        Assert.StartsWith("A field is too long", _model.Error, StringComparison.Ordinal);
        Assert.Empty(CreateCalls);
    }

    [Fact]
    public async Task Says_when_the_server_refuses_the_offer()
    {
        _model.Title = "Developer";
        _model.Company = "Acme";
        _client.CreateFailure = new ApiRejectedException("validation_failed", "400");

        await _model.SaveCommand.ExecuteAsync(null);

        Assert.Equal("The server refused the offer. Check the fields and try again.", _model.Error);
        Assert.Empty(_navigator.Visits);
    }

    [Fact]
    public async Task Keeps_working_after_the_page_disposed_it()
    {
        _model.Title = "A";
        _model.Dispose();

        _model.Title = "AB";
        _model.Company = "Acme";
        _time.Advance(NewOfferViewModel.DuplicateCheckDelay);
        await _model.DuplicateTask;

        Assert.Contains("duplicates:|Acme|AB", _client.Calls);
    }

    [Fact]
    public async Task A_failing_duplicate_check_never_escapes_the_background_task()
    {
        _client.DuplicateFailure = new SessionExpiredException("401");
        _model.Title = "Developer";
        _model.Company = "Acme";

        _time.Advance(NewOfferViewModel.DuplicateCheckDelay);
        await _model.DuplicateTask;

        Assert.True(_model.DuplicateTask.IsCompletedSuccessfully);
        Assert.False(_model.HasExact);
    }

    [Fact]
    public async Task Cancelling_clears_the_form_and_returns_to_the_list()
    {
        _model.Title = "Developer";

        await _model.CancelCommand.ExecuteAsync(null);

        Assert.Equal(string.Empty, _model.Title);
        Assert.Equal(["offers"], _navigator.Visits);
    }
}

/// <summary>The form started from the clipboard (the tray icon's "New offer from the clipboard").</summary>
public sealed class NewOfferDraftTests : IDisposable
{
    private readonly UiCulture _culture = new("en-US");
    private readonly FakeOfferClient _client = new();
    private readonly MemoryOfferStore _store = new();
    private readonly FakeNetwork _network = new();
    private readonly MemoryPendingChanges _queue = new();
    private readonly NewOfferDraft _draft = new();
    private readonly NewOfferViewModel _model;

    public NewOfferDraftTests() =>
        _model = new NewOfferViewModel(
            _client, _store, TestSync.Create(_store, _queue, _client, _network), _network, new FakeNavigator(),
            new FakeAuth { Current = new Account("ada@example.com", null, SignInMethod.Development) }, TimeProvider.System, draft: _draft);

    public void Dispose()
    {
        _model.Dispose();
        _culture.Dispose();
    }

    [Fact]
    public void A_copied_link_becomes_the_offers_link_and_the_next_form_starts_empty()
    {
        _draft.Set("  https://justjoin.it/job-offer/contoso-dotnet-developer  ");

        _model.Reset();

        Assert.Equal("https://justjoin.it/job-offer/contoso-dotnet-developer", _model.Url);
        Assert.Equal(string.Empty, _model.OfferText);

        _model.Reset();
        Assert.Equal(string.Empty, _model.Url);
    }

    [Theory]
    [InlineData(".NET Developer at Contoso\nWe use C# and SQL.")]
    [InlineData("https://justjoin.it/job-offer/contoso and more text")]
    [InlineData("justjoin.it/job-offer/contoso")]
    public void Any_other_copied_text_becomes_the_offers_text_to_fill_the_form_from(string copied)
    {
        _draft.Set(copied);

        _model.Reset();

        Assert.Equal(string.Empty, _model.Url);
        Assert.Equal(copied.Trim(), _model.OfferText);
    }

    [Fact]
    public void Empty_or_too_long_text_is_handled()
    {
        _draft.Set("   ");
        _model.Reset();
        Assert.Equal(string.Empty, _model.OfferText);

        _draft.Set(new string('x', NewOfferViewModel.DescriptionMaxLength + 10));
        _model.Reset();
        Assert.Equal(NewOfferViewModel.DescriptionMaxLength, _model.OfferText.Length);
    }
}
