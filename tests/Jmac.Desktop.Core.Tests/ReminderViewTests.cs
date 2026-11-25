using Jmac.Desktop.Core.Accounts;
using Jmac.Desktop.Core.Offers;
using Jmac.Desktop.Core.Settings;
using Jmac.Desktop.Core.Sync;
using Jmac.Desktop.Core.ViewModels;

namespace Jmac.Desktop.Core.Tests;

/// <summary>The reminders in the offer's details: added, listed and marked done, also offline.</summary>
public sealed class ReminderViewTests : IDisposable
{
    private readonly UiCulture _culture = new("en-US");
    private readonly MemoryOfferStore _store = new();
    private readonly MemoryPendingChanges _queue = new();
    private readonly MemoryReminderStore _reminders = new();
    private readonly FakeOfferClient _client = new();
    private readonly FakeNetwork _network = new() { IsOnline = false };
    private readonly OfferSync _sync;
    private readonly OffersViewModel _model;

    public ReminderViewTests()
    {
        _sync = new OfferSync(_store, _queue, _client, _client, new MemorySettingsStore(), _network, TimeProvider.System, reminders: _reminders);
        _model = new OffersViewModel(
            _store, _sync, _queue, _client, _network, new FakeNavigator(),
            new FakeAuth { Current = new Account("ada@example.com", null, SignInMethod.Development) }, new FakeShell(), new FakeOfferFiles(), TestSync.MainCvs(),
            reminders: _reminders);
    }

    public void Dispose()
    {
        _sync.Dispose();
        _culture.Dispose();
    }

    [Fact]
    public async Task A_reminder_is_added_to_the_selected_offer_listed_and_marked_done_offline()
    {
        var offer = OfferData.Detail(OfferData.Summary(".NET Developer", "Contoso"));
        _store.Offers[offer.Summary.Id] = offer;
        await _model.LoadCommand.ExecuteAsync(null);
        _model.Selected = _model.Offers[0];
        await _model.DetailTask;
        Assert.True(_model.HasReminderStore);
        Assert.Empty(_model.Reminders);

        _model.NewReminderDate = new DateTime(2026, 12, 1, 0, 0, 0, DateTimeKind.Local);
        _model.NewReminderText = "  Call back  ";
        await _model.AddReminderCommand.ExecuteAsync(null);

        var row = Assert.Single(_model.Reminders);
        Assert.Equal(("Call back", false), (row.Text, row.Done));
        Assert.Equal(string.Empty, _model.NewReminderText);
        var saved = Assert.Single(_reminders.Reminders.Values);
        Assert.Equal(new DateTime(2026, 12, 1, 9, 0, 0, DateTimeKind.Local), saved.DueAt.LocalDateTime);
        Assert.Equal(PendingKind.CreateReminder, Assert.Single(_queue.Changes).Kind);

        await _model.CompleteReminderCommand.ExecuteAsync(row);
        Assert.True(Assert.Single(_model.Reminders).Done);
        Assert.Contains("done", _model.Reminders[0].AccessibleName, StringComparison.Ordinal);
    }

    [Fact]
    public async Task An_empty_or_too_long_reminder_says_what_to_write()
    {
        var offer = OfferData.Detail(OfferData.Summary(".NET Developer", "Contoso"));
        _store.Offers[offer.Summary.Id] = offer;
        await _model.LoadCommand.ExecuteAsync(null);
        _model.Selected = _model.Offers[0];
        await _model.DetailTask;

        _model.NewReminderText = "   ";
        await _model.AddReminderCommand.ExecuteAsync(null);
        Assert.Equal("Write what to do, in at most 500 characters.", _model.ReminderMessage);

        _model.NewReminderText = new string('r', Reminder.MaxTextLength + 1);
        await _model.AddReminderCommand.ExecuteAsync(null);
        Assert.Empty(_reminders.Reminders);
        Assert.Empty(_queue.Changes);
    }
}
