using Jmac.Desktop.Core.Accounts;
using Jmac.Desktop.Core.Cvs;
using Jmac.Desktop.Core.Files;
using Jmac.Desktop.Core.Offers;
using Jmac.Desktop.Core.Settings;
using Jmac.Desktop.Core.Sync;
using Jmac.Desktop.Core.Users;
using Jmac.Desktop.Core.ViewModels;

namespace Jmac.Desktop.Core.Tests;

/// <summary>The details in tabs: the chosen tab, what each tab shows, and nothing lost when another offer is selected.</summary>
public sealed class OfferTabTests : IDisposable
{
    private readonly UiCulture _culture = new("en-US");
    private readonly MemoryOfferStore _store = new();
    private readonly MemoryPendingChanges _queue = new();
    private readonly MemoryReminderStore _reminders = new();
    private readonly FakeOfferClient _client = new();
    private readonly FakeNetwork _network = new();
    private readonly FakeOfferFiles _files = new();
    private readonly FakeHistory _history = new();
    private readonly FakeNavigator _navigator = new();
    private readonly FakeCvClient _cvs = new();
    private readonly FakeCvPdfs _pdfs = new();
    private readonly string _folder = Directory.CreateTempSubdirectory("jmac-offer-tabs-").FullName;
    private readonly OfferSync _sync;
    private readonly OffersViewModel _model;

    public OfferTabTests()
    {
        _sync = new OfferSync(_store, _queue, _client, _client, new MemorySettingsStore(), _network, TimeProvider.System, reminders: _reminders);
        _model = new OffersViewModel(
            _store, _sync, _queue, _client, _network, _navigator,
            new FakeAuth { Current = new Account("ada@example.com", null, SignInMethod.Development) }, new FakeShell(), _files, TestSync.MainCvs(_cvs, _pdfs),
            reminders: _reminders, history: _history);
    }

    public void Dispose()
    {
        _sync.Dispose();
        _culture.Dispose();
        Directory.Delete(_folder, recursive: true);
        if (Directory.Exists(_pdfs.Folder))
        {
            Directory.Delete(_pdfs.Folder, recursive: true);
        }
    }

    private OfferDetail ServerOffer(string title, string? cvLanguage = null)
    {
        var offer = OfferData.Detail(OfferData.Summary(title, "Contoso") with { CvLanguage = cvLanguage });
        _client.Offers[offer.Summary.Id] = offer;
        return offer;
    }

    private async Task SelectAsync(OfferDetail offer)
    {
        _model.Selected = _model.Offers.Single(row => row.Offer.Id == offer.Summary.Id);
        await _model.DetailTask;
    }

    private string Title(OfferTab tab) => _model.Tabs.Single(t => t.Tab == tab).Title;

    [Fact]
    public async Task The_details_open_on_the_overview_and_the_chosen_tab_stays_for_the_next_offer()
    {
        var first = ServerOffer("Developer");
        var second = ServerOffer("Tester");
        await _model.LoadCommand.ExecuteAsync(null);
        await SelectAsync(first);

        Assert.Equal([OfferTab.Overview, OfferTab.Cv, OfferTab.Files, OfferTab.History], _model.Tabs.Select(t => t.Tab));
        Assert.True(_model.IsOverviewTab);
        var files = _model.Tabs[2];

        _model.ShowTabCommand.Execute(OfferTab.Files);
        Assert.Equal((false, false, true, false), (_model.IsOverviewTab, _model.IsCvTab, _model.IsFilesTab, _model.IsHistoryTab));

        await SelectAsync(second);
        Assert.True(_model.IsFilesTab);
        Assert.Equal("Files, selected tab", Assert.Single(_model.Tabs, t => t.IsSelected).AccessibleName);
        // The same object: a new one would be a new button, and the keyboard would lose its place.
        Assert.Same(files, _model.Tabs[2]);
    }

    [Fact]
    public async Task The_files_tab_says_how_many_files_the_offer_has()
    {
        var with = ServerOffer("Developer");
        var without = ServerOffer("Tester");
        _files.Views[with.Summary.Id] = new OfferFilesView(_folder, [new FolderEntry(
            Guid.NewGuid(), "01 CV", _folder, false, [new FileEntry("cv.pdf", Path.Combine(_folder, "cv.pdf"), FileState.Synced)], FolderKind.Cv)]);
        await _model.LoadCommand.ExecuteAsync(null);

        await SelectAsync(with);
        Assert.Equal("Files (1)", Title(OfferTab.Files));

        await SelectAsync(without);
        Assert.Equal("Files", Title(OfferTab.Files));
    }

    [Fact]
    public async Task The_history_is_read_only_for_its_tab_the_newest_stage_first()
    {
        var offer = ServerOffer("Developer");
        _history.Changes[offer.Summary.Id] =
        [
            new StageChange(null, StageId.Saved, Day(1), null),
            new StageChange(StageId.Saved, StageId.Applied, Day(3), "Sent by the form"),
        ];
        await _model.LoadCommand.ExecuteAsync(null);
        await SelectAsync(offer);
        Assert.Empty(_history.Calls);

        _model.Tab = OfferTab.History;
        await _model.HistoryTask;

        Assert.Equal(["Saved → Applied", "Saved"], _model.StageHistory.Select(row => row.Text));
        Assert.Equal(["Sent by the form", null], _model.StageHistory.Select(row => row.Note));
        Assert.Null(_model.HistoryMessage);
    }

    [Fact]
    public async Task The_history_of_the_previous_offer_never_shows_for_the_next_one()
    {
        var slow = ServerOffer("Developer");
        var next = ServerOffer("Tester");
        _history.Changes[slow.Summary.Id] = [new StageChange(null, StageId.Rejected, Day(1), null)];
        _history.Changes[next.Summary.Id] = [new StageChange(null, StageId.Saved, Day(2), null)];
        await _model.LoadCommand.ExecuteAsync(null);
        await SelectAsync(slow);
        var gate = _history.Gates[slow.Summary.Id] = new TaskCompletionSource();
        _model.Tab = OfferTab.History;
        var late = _model.HistoryTask;

        await SelectAsync(next);
        gate.SetResult();
        await late;

        Assert.Equal("Saved", Assert.Single(_model.StageHistory).Text);
    }

    [Fact]
    public async Task A_stage_changed_here_joins_the_open_history()
    {
        var offer = ServerOffer("Developer");
        await _model.LoadCommand.ExecuteAsync(null);
        await SelectAsync(offer);
        _model.Tab = OfferTab.History;
        await _model.HistoryTask;
        _history.Changes[offer.Summary.Id] = [new StageChange(StageId.Applied, StageId.Rejected, Day(5), null)];

        _model.DetailStage = _model.Stages.Single(s => s.Value == StageId.Rejected);
        await _model.DetailTask;

        Assert.Equal("Applied → Rejected", Assert.Single(_model.StageHistory).Text);
    }

    [Fact]
    public async Task Without_the_server_the_history_says_why_it_is_empty()
    {
        var offer = ServerOffer("Developer");
        await _model.LoadCommand.ExecuteAsync(null);
        await SelectAsync(offer);

        _history.Failure = new ApiUnavailableException("down");
        _model.Tab = OfferTab.History;
        await _model.HistoryTask;
        Assert.StartsWith("The history of the stages could not be loaded", _model.HistoryMessage, StringComparison.Ordinal);

        _model.Tab = OfferTab.Overview;
        _network.IsOnline = false;
        _model.Tab = OfferTab.History;
        await _model.HistoryTask;
        Assert.StartsWith("Offline:", _model.HistoryMessage, StringComparison.Ordinal);
    }

    [Fact]
    public async Task The_next_reminder_is_the_earliest_one_not_done_and_belongs_to_the_selected_offer()
    {
        var offer = ServerOffer("Developer");
        var other = ServerOffer("Tester");
        await _model.LoadCommand.ExecuteAsync(null);
        var done = new Reminder(Guid.CreateVersion7(), offer.Summary.Id, DateTimeOffset.Now.AddDays(1), "Old", DateTimeOffset.Now);
        var late = new Reminder(Guid.CreateVersion7(), offer.Summary.Id, DateTimeOffset.Now.AddDays(9), "Later", null);
        var soon = new Reminder(Guid.CreateVersion7(), offer.Summary.Id, DateTimeOffset.Now.AddDays(2), "Call back", null);
        foreach (var reminder in new[] { done, late, soon })
        {
            _reminders.Reminders[reminder.Id] = reminder;
        }

        await SelectAsync(offer);
        Assert.Equal("Call back", _model.NextReminder?.Text);

        await _model.CompleteReminderCommand.ExecuteAsync(_model.NextReminder);
        Assert.Equal("Later", _model.NextReminder?.Text);

        await SelectAsync(other);
        Assert.Equal("No reminder", _model.NextReminderText);
    }

    [Fact]
    public async Task A_reminder_after_its_day_is_called_overdue()
    {
        var offer = ServerOffer("Developer");
        var reminder = new Reminder(Guid.CreateVersion7(), offer.Summary.Id, DateTimeOffset.Now.AddDays(-2), "Call back", null);
        _reminders.Reminders[reminder.Id] = reminder;
        await _model.LoadCommand.ExecuteAsync(null);

        await SelectAsync(offer);

        Assert.EndsWith("overdue: Call back", _model.NextReminderText, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_reminder_being_typed_waits_with_its_own_offer()
    {
        var first = ServerOffer("Developer");
        var second = ServerOffer("Tester");
        await _model.LoadCommand.ExecuteAsync(null);
        await SelectAsync(first);
        _model.ToggleRemindersCommand.Execute(null);
        _model.NewReminderText = "Ask about the task";
        _model.NewReminderDate = new DateTime(2027, 1, 15, 0, 0, 0, DateTimeKind.Local);

        await SelectAsync(second);
        Assert.Equal(string.Empty, _model.NewReminderText);
        Assert.False(_model.IsRemindersOpen);

        await SelectAsync(first);
        Assert.Equal("Ask about the task", _model.NewReminderText);
        Assert.Equal(new DateTime(2027, 1, 15, 0, 0, 0, DateTimeKind.Local), _model.NewReminderDate);
        Assert.True(_model.IsRemindersOpen);
    }

    [Fact]
    public async Task The_closed_panel_says_which_filters_are_on_and_they_are_cleared_at_once()
    {
        ServerOffer("Developer");
        await _model.LoadCommand.ExecuteAsync(null);
        Assert.Equal(("Filters and view", false), (_model.MenuText, _model.HasFilters));

        _model.StageFilter = _model.StageFilters.Single(s => s.Value == StageId.Rejected);
        _model.InProgressOnly = true;

        Assert.Empty(_model.Offers);
        Assert.False(_model.IsMenuOpen);
        Assert.Equal("Filters and view (2)", _model.MenuText);
        Assert.Equal("Filters on: Rejected, In progress only", _model.FilterText);

        _model.ClearFiltersCommand.Execute(null);
        Assert.Single(_model.Offers);
        Assert.False(_model.HasFilters);
    }

    [Theory]
    [InlineData("pl", "Add main CV (PL)", "CV PL.pdf")]
    [InlineData("en", "Add main CV (EN)", "CV EN.pdf")]
    [InlineData(null, "Add main CV (EN)", "CV EN.pdf")]
    public async Task One_button_adds_the_main_cv_in_the_language_of_the_offer(string? language, string text, string file)
    {
        var offer = ServerOffer("Developer", language);
        _files.Views[offer.Summary.Id] = new OfferFilesView(_folder, [new FolderEntry(Guid.NewGuid(), "01 CV", _folder, false, [], FolderKind.Cv)]);
        foreach (var cvLanguage in new[] { "pl", "en" })
        {
            var cv = new CvSummary(Guid.NewGuid(), $"CV {cvLanguage.ToUpperInvariant()}", cvLanguage, true, 1, null, DateTimeOffset.UnixEpoch);
            _cvs.Cvs.Add(cv);
            _cvs.Versions[cv.Id] = [new CvVersion(Guid.NewGuid(), 1, "User", null, DateTimeOffset.UnixEpoch)];
        }

        await _model.LoadCommand.ExecuteAsync(null);
        await SelectAsync(offer);
        Assert.Equal(text, _model.AddMainCvText);

        await _model.AddMainCvCommand.ExecuteAsync(null);

        Assert.Equal(file, Path.GetFileName(Assert.Single(Directory.GetFiles(_folder))));
    }

    [Fact]
    public async Task The_palette_reaches_what_the_tabs_hold_and_opens_the_right_one()
    {
        var offer = ServerOffer("Developer");
        await _model.LoadCommand.ExecuteAsync(null);
        await SelectAsync(offer);
        var palette = new CommandPaletteViewModel(_model, _navigator);
        palette.Open();

        // An empty query keeps the short list.
        Assert.DoesNotContain(palette.Items, item => item.Title == "Show: Files");

        palette.Query = "show: files";
        await palette.RunCommand.ExecuteAsync(null);
        Assert.True(_model.IsFilesTab);
        Assert.Equal($"offers:{offer.Summary.Id}", _navigator.Visits[^1]);

        palette.Query = "check match";
        await palette.RunCommand.ExecuteAsync(null);
        Assert.True(_model.IsCvTab);

        palette.Query = "reminders";
        await palette.RunCommand.ExecuteAsync(null);
        Assert.True(_model.IsRemindersOpen);

        // Nothing to open for an offer without a link.
        palette.Query = "posting";
        Assert.Empty(palette.Items);
    }

    private static DateTimeOffset Day(int day) => new(2026, 11, day, 12, 0, 0, TimeSpan.Zero);

    private sealed class FakeHistory : IOfferHistory
    {
        public Dictionary<Guid, IReadOnlyList<StageChange>> Changes { get; } = [];

        public Dictionary<Guid, TaskCompletionSource> Gates { get; } = [];

        public List<Guid> Calls { get; } = [];

        public Exception? Failure { get; set; }

        public async Task<IReadOnlyList<StageChange>> GetHistoryAsync(Guid id, CancellationToken cancellationToken)
        {
            Calls.Add(id);
            if (Failure is not null)
            {
                throw Failure;
            }

            if (Gates.TryGetValue(id, out var gate))
            {
                await gate.Task;
            }

            return Changes.GetValueOrDefault(id) ?? [];
        }
    }
}
