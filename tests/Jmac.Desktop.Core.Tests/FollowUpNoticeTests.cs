using Jmac.Desktop.Core.Accounts;
using Jmac.Desktop.Core.Offers;
using Jmac.Desktop.Core.Settings;
using Jmac.Desktop.Core.ViewModels;
using Microsoft.Extensions.Time.Testing;

namespace Jmac.Desktop.Core.Tests;

/// <summary>The system's notifications as a list of what was shown.</summary>
internal sealed class FakeNotifications : ISystemNotifications
{
    public bool IsSupported { get; set; } = true;

    public List<SystemNotice> Shown { get; } = [];

    public Task ShowAsync(SystemNotice notice, CancellationToken cancellationToken)
    {
        Shown.Add(notice);
        return Task.CompletedTask;
    }
}

public sealed class FollowUpNoticeTests : IDisposable
{
    private readonly UiCulture _culture = new("en-US");
    private readonly MemoryOfferStore _store = new();
    private readonly MemorySettingsStore _settings = new();
    private readonly FakeNotifications _notifications = new();
    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 11, 20, 12, 0, 0, TimeSpan.Zero));
    private readonly FollowUpNotifier _notifier;

    public FollowUpNoticeTests() =>
        _notifier = new FollowUpNotifier(new FollowUps(_settings, _time), _store, _settings, _notifications, _time);

    public void Dispose() => _culture.Dispose();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private OfferSummary Offer(string title, string company, int daysAgo, StageId stage = StageId.Applied)
    {
        var summary = OfferData.Summary(title, company, stage) with { UpdatedAt = _time.GetUtcNow().AddDays(-daysAgo) };
        _store.Offers[summary.Id] = OfferData.Detail(summary);
        return summary;
    }

    [Fact]
    public async Task Tells_about_an_offer_that_waits_for_a_follow_up_once_and_again_a_week_later()
    {
        var due = Offer(".NET Developer", "Contoso", daysAgo: 8);
        Offer("Tester", "Fabrikam", daysAgo: 30, StageId.Rejected);

        Assert.Equal(1, await _notifier.NotifyAsync(Ct));

        var notice = Assert.Single(_notifications.Shown);
        Assert.Equal(new SystemNotice("Time to follow up", ".NET Developer at Contoso: no news for 7 days.", due.Id), notice);

        // The next syncs of the day say nothing more; a week later it still waits, so it is mentioned again.
        Assert.Equal(0, await _notifier.NotifyAsync(Ct));
        _time.Advance(TimeSpan.FromDays(6));
        Assert.Equal(0, await _notifier.NotifyAsync(Ct));
        _time.Advance(TimeSpan.FromDays(1));
        Assert.Equal(1, await _notifier.NotifyAsync(Ct));
        Assert.Equal(2, _notifications.Shown.Count);
    }

    [Fact]
    public async Task Several_offers_come_in_one_notice_that_names_a_few_and_counts_the_rest()
    {
        for (var i = 1; i <= 5; i++)
        {
            Offer($"Role {i}", $"Company {i}", daysAgo: 20 - i);
        }

        Assert.Equal(5, await _notifier.NotifyAsync(Ct));

        var notice = Assert.Single(_notifications.Shown);
        Assert.Null(notice.OfferId);
        Assert.Equal(
            "5 applications have had no news for 7 days: Role 1 (Company 1), Role 2 (Company 2), Role 3 (Company 3) and 2 more.",
            notice.Body);
    }

    [Fact]
    public async Task An_offer_that_got_an_answer_and_waits_again_later_is_new_again()
    {
        // Reminders after 3 days: it can wait again sooner than a notice would be repeated.
        await new FollowUps(_settings, _time).SetDaysAsync(3, Ct);
        var offer = Offer(".NET Developer", "Contoso", daysAgo: 8);
        await _notifier.NotifyAsync(Ct);

        // An answer (the stage changed): it no longer waits, and is forgotten.
        var answered = offer with { Stage = StageId.HrContact, UpdatedAt = _time.GetUtcNow() };
        _store.Offers[offer.Id] = OfferData.Detail(answered);
        Assert.Equal(0, await _notifier.NotifyAsync(Ct));

        _time.Advance(TimeSpan.FromDays(3));
        Assert.Equal(1, await _notifier.NotifyAsync(Ct));
        Assert.Equal(2, _notifications.Shown.Count);
    }

    [Fact]
    public async Task Tells_about_a_reminder_once_when_its_day_comes_and_never_about_one_done()
    {
        var reminders = new MemoryReminderStore();
        var notifier = new FollowUpNotifier(new FollowUps(_settings, _time), _store, _settings, _notifications, _time, reminders);
        var offer = Offer(".NET Developer", "Contoso", daysAgo: 0);
        var due = new Reminder(Guid.CreateVersion7(), offer.Id, _time.GetUtcNow().AddDays(1), "Send the task", null);
        await reminders.SaveAsync(due, Ct);
        await reminders.SaveAsync(new Reminder(Guid.CreateVersion7(), offer.Id, _time.GetUtcNow().AddDays(-1), "Already done", _time.GetUtcNow()), Ct);

        Assert.Equal(0, await notifier.NotifyAsync(Ct));
        _time.Advance(TimeSpan.FromDays(1));
        Assert.Equal(1, await notifier.NotifyAsync(Ct));
        Assert.Equal(new SystemNotice("Reminder", "Send the task (.NET Developer at Contoso)", offer.Id), Assert.Single(_notifications.Shown));

        // Once: the next loads say nothing more about it.
        Assert.Equal(0, await notifier.NotifyAsync(Ct));

        // Two at once: one notice that names them.
        await reminders.SaveAsync(new Reminder(Guid.CreateVersion7(), offer.Id, _time.GetUtcNow(), "Call back", null), Ct);
        await reminders.SaveAsync(new Reminder(Guid.CreateVersion7(), offer.Id, _time.GetUtcNow(), "Ask about the salary", null), Ct);
        Assert.Equal(2, await notifier.NotifyAsync(Ct));
        Assert.Equal("2 reminders are due: Call back; Ask about the salary.", _notifications.Shown[^1].Body);
        Assert.Null(_notifications.Shown[^1].OfferId);
    }

    [Fact]
    public async Task Says_nothing_when_turned_off_or_when_the_system_has_no_notifications()
    {
        Offer(".NET Developer", "Contoso", daysAgo: 8);

        Assert.True(await _notifier.GetEnabledAsync(Ct));
        await _notifier.SetEnabledAsync(false, Ct);
        Assert.Equal(0, await _notifier.NotifyAsync(Ct));

        await _notifier.SetEnabledAsync(true, Ct);
        _notifications.IsSupported = false;
        Assert.Equal(0, await _notifier.NotifyAsync(Ct));
        Assert.Empty(_notifications.Shown);
    }

    [Fact]
    public async Task The_offer_list_tells_after_it_loads_and_never_fails_because_of_a_notice()
    {
        var network = new FakeNetwork();
        var queue = new MemoryPendingChanges();
        var client = new FakeOfferClient();
        var offer = OfferData.Detail(OfferData.Summary(".NET Developer", "Contoso", StageId.Applied) with { UpdatedAt = _time.GetUtcNow().AddDays(-9) });
        client.Offers[offer.Summary.Id] = offer;
        var model = new OffersViewModel(
            _store, TestSync.Create(_store, queue, client, network), queue, client, network, new FakeNavigator(),
            new FakeAuth { Current = new Account("ada@example.com", null, SignInMethod.Development) }, new FakeShell(), new FakeOfferFiles(), TestSync.MainCvs(),
            new FollowUps(_settings, _time), notifier: _notifier);

        await model.LoadCommand.ExecuteAsync(null);

        Assert.Equal(offer.Summary.Id, Assert.Single(_notifications.Shown).OfferId);
    }

    [Fact]
    public async Task The_setting_is_saved_with_the_other_settings()
    {
        var model = new SettingsViewModel(
            new SettingsService(_settings, new Uri("https://api.example.com/"), Path.GetTempPath()), new FakeThemes(), reminderNotices: _notifier);
        await model.LoadCommand.ExecuteAsync(null);
        Assert.True(model.HasReminderNotices);
        Assert.True(model.ReminderNotices);

        model.ReminderNotices = false;
        await model.SaveCommand.ExecuteAsync(null);

        Assert.False(await _notifier.GetEnabledAsync(Ct));
    }
}
