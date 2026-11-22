using Jmac.Desktop.Core.Accounts;
using Jmac.Desktop.Core.Sync;
using Jmac.Desktop.Core.Users;
using Jmac.Desktop.Core.ViewModels;

namespace Jmac.Desktop.Core.Tests;

public sealed class StartViewModelTests
{
    private readonly FakeAuth _auth = new() { Current = new Account("ada@example.com", "Ada", SignInMethod.Microsoft) };
    private readonly FakeNavigator _navigator = new();
    private readonly FakeUsers _users = new();
    private readonly FakeNetwork _network = new();

    private readonly MemoryOfferStore _offers = new();
    private readonly MemorySettingsStore _settings = new();
    private readonly MemoryPendingChanges _queue = new();

    private StartViewModel Create() => new(_users, _auth, _navigator, _network, TestSync.Accounts(_offers, _queue, _settings));

    [Fact]
    public async Task Shows_the_user_from_the_server_when_online()
    {
        using var culture = new UiCulture("en-US");
        var model = Create();

        await model.LoadCommand.ExecuteAsync(null);

        Assert.Equal(ConnectionState.Online, model.Connection);
        Assert.Equal("Signed in as Ada Lovelace", model.SignedInAs);
        Assert.Equal("AI requests a day: 60", model.AiQuota);
        Assert.Equal("Online", model.ConnectionText);
        Assert.False(model.IsLoading);
    }

    [Fact]
    public async Task Works_offline_with_the_signed_in_account()
    {
        using var culture = new UiCulture("en-US");
        _network.IsOnline = false;
        var model = Create();

        await model.LoadCommand.ExecuteAsync(null);

        Assert.Equal(ConnectionState.Offline, model.Connection);
        Assert.Equal("Signed in as Ada", model.SignedInAs);
        Assert.Null(model.AiQuota);
        Assert.Equal("Offline", model.ConnectionText);
    }

    [Fact]
    public async Task Says_when_the_server_cannot_be_reached()
    {
        using var culture = new UiCulture("pl-PL");
        _users.Failure = new ApiUnavailableException("down");
        var model = Create();

        await model.LoadCommand.ExecuteAsync(null);

        Assert.Equal(ConnectionState.Unavailable, model.Connection);
        Assert.Equal("Serwer niedostępny", model.ConnectionText);
        Assert.Equal("Zalogowano jako Ada", model.SignedInAs);
        Assert.Empty(_navigator.Visits);
    }

    [Fact]
    public async Task Sends_the_user_to_sign_in_when_the_session_has_ended()
    {
        _users.Failure = new SessionExpiredException("401");
        var model = Create();

        await model.LoadCommand.ExecuteAsync(null);

        Assert.Equal(["sign-out"], _auth.Calls);
        Assert.Equal(["sign-in"], _navigator.Visits);
    }

    [Fact]
    public async Task Signs_out()
    {
        var model = Create();
        await model.LoadCommand.ExecuteAsync(null);

        await model.SignOutCommand.ExecuteAsync(null);

        Assert.Null(model.User);
        Assert.Null(_auth.Current);
        Assert.Equal(["sign-in"], _navigator.Visits);
    }

    [Fact]
    public async Task Warns_before_signing_out_with_changes_not_sent_yet()
    {
        using var culture = new UiCulture("en-US");
        _queue.Changes.Add(new PendingChange(Guid.NewGuid(), PendingKind.ChangeStage, Guid.NewGuid(), null, Offers.StageId.Rejected, Guid.NewGuid(), DateTimeOffset.UnixEpoch));
        var model = Create();

        await model.SignOutCommand.ExecuteAsync(null);

        Assert.StartsWith("Changes made on this computer and not sent yet: 1.", model.SignOutWarning, StringComparison.Ordinal);
        Assert.NotNull(_auth.Current);
        Assert.Single(_queue.Changes);
        Assert.Empty(_navigator.Visits);

        await model.SignOutCommand.ExecuteAsync(null);

        Assert.Null(model.SignOutWarning);
        Assert.Null(_auth.Current);
        Assert.Empty(_queue.Changes);
        Assert.Equal(["sign-in"], _navigator.Visits);
    }

    [Fact]
    public async Task Warns_again_when_the_number_of_waiting_changes_changed_and_forgets_an_old_warning()
    {
        using var culture = new UiCulture("en-US");
        var change = new PendingChange(Guid.NewGuid(), PendingKind.ChangeStage, Guid.NewGuid(), null, Offers.StageId.Rejected, Guid.NewGuid(), DateTimeOffset.UnixEpoch);
        _queue.Changes.Add(change);
        var model = Create();
        await model.SignOutCommand.ExecuteAsync(null);

        // One more change made meanwhile: the second click warns about two.
        _queue.Changes.Add(change with { Id = Guid.NewGuid() });
        await model.SignOutCommand.ExecuteAsync(null);
        Assert.StartsWith("Changes made on this computer and not sent yet: 2.", model.SignOutWarning, StringComparison.Ordinal);
        Assert.NotNull(_auth.Current);

        // Sent in the background: showing the page again drops the old warning.
        _queue.Changes.Clear();
        await model.LoadCommand.ExecuteAsync(null);
        Assert.Null(model.SignOutWarning);
    }
}
