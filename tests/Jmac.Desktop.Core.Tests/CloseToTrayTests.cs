using Jmac.Desktop.Core.Offers;
using Jmac.Desktop.Core.Platform;
using Jmac.Desktop.Core.Settings;

namespace Jmac.Desktop.Core.Tests;

public sealed class CloseToTrayTests : IDisposable
{
    private readonly UiCulture _culture = new("en-US");
    private readonly MemorySettingsStore _settings = new();
    private readonly FakeNotifications _notifications = new();

    public void Dispose() => _culture.Dispose();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Theory]
    [InlineData(true, false, true)]
    [InlineData(false, false, false)]
    [InlineData(true, true, false)]
    [InlineData(false, true, false)]
    public void Closing_hides_the_window_only_with_a_way_back_and_while_windows_stays_on(bool trayIconShown, bool systemEnding, bool hides) =>
        Assert.Equal(hides, new CloseToTray(_settings).Hides(trayIconShown, systemEnding));

    [Fact]
    public void After_quit_the_window_is_not_kept()
    {
        var closing = new CloseToTray(_settings);
        closing.Quit();

        Assert.False(closing.Hides(trayIconShown: true, systemEnding: false));
    }

    [Fact]
    public async Task The_first_close_on_this_computer_says_where_the_app_went()
    {
        var closing = new CloseToTray(_settings, _notifications);
        await closing.TellOnceAsync(Ct);
        await closing.TellOnceAsync(Ct);

        var notice = Assert.Single(_notifications.Shown);
        Assert.Equal("The app is still running", notice.Title);
        Assert.Contains("choose Quit", notice.Body, StringComparison.Ordinal);

        // Also after a restart of the app.
        await new CloseToTray(_settings, _notifications).TellOnceAsync(Ct);
        Assert.Single(_notifications.Shown);
    }

    [Fact]
    public async Task The_notice_is_in_the_language_of_the_app()
    {
        using var polish = new UiCulture("pl-PL");
        await new CloseToTray(_settings, _notifications).TellOnceAsync(Ct);

        Assert.Equal("Aplikacja nadal działa", Assert.Single(_notifications.Shown).Title);
    }

    [Fact]
    public async Task A_notice_that_could_not_be_shown_is_tried_after_the_next_start()
    {
        await new CloseToTray(_settings, new BrokenNotifications()).TellOnceAsync(Ct);
        Assert.Empty(_settings.Values);

        _notifications.IsSupported = false;
        await new CloseToTray(_settings, _notifications).TellOnceAsync(Ct);
        Assert.Empty(_notifications.Shown);

        _notifications.IsSupported = true;
        await new CloseToTray(_settings, _notifications).TellOnceAsync(Ct);
        Assert.Single(_notifications.Shown);
    }

    private sealed class BrokenNotifications : ISystemNotifications
    {
        public bool IsSupported => true;

        public Task ShowAsync(SystemNotice notice, CancellationToken cancellationToken) => throw new InvalidOperationException("Not registered.");
    }
}
