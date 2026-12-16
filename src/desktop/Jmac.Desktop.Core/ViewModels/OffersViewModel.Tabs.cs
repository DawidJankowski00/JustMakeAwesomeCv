using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Jmac.Desktop.Core.Cvs;
using Jmac.Desktop.Core.Offers;
using Jmac.Desktop.Core.Resources;
using Jmac.Desktop.Core.Users;

namespace Jmac.Desktop.Core.ViewModels;

/// <summary>The parts of an offer's details, in the order the page shows them.</summary>
public enum OfferTab
{
    Overview,
    Cv,
    Files,
    History,
}

/// <summary>A tab of the details: the same object for as long as the page lives, so the focus stays on the chosen one.</summary>
public sealed partial class OfferTabItem(OfferTab tab) : ObservableObject
{
    public OfferTab Tab => tab;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(AccessibleName))]
    public partial string Title { get; set; } = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(AccessibleName))]
    public partial bool IsSelected { get; set; }

    public string AccessibleName => IsSelected ? Texts.Format("offers.tabSelected", Title) : Title;
}

/// <summary>A change of the stage as the history shows it.</summary>
public sealed record StageChangeRow(string When, string Text, string? Note);

/// <summary>What the page shows at once and what waits behind a tab, a menu or a button.</summary>
public sealed partial class OffersViewModel
{
    /// <summary>The reminders typed but not added yet, kept with the offer they were typed for.</summary>
    private readonly Dictionary<Guid, (string Text, DateTime Date)> _newReminders = [];

    private Guid? _newReminderOf;
    private int _historyVersion;

    private IReadOnlyList<OfferTabItem>? _tabs;

    public IReadOnlyList<OfferTabItem> Tabs => _tabs ??= CreateTabs();

    /// <summary>The chosen tab; it stays when another offer is selected.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsOverviewTab), nameof(IsCvTab), nameof(IsFilesTab), nameof(IsHistoryTab))]
    public partial OfferTab Tab { get; set; } = OfferTab.Overview;

    public bool IsOverviewTab => Tab == OfferTab.Overview;

    public bool IsCvTab => Tab == OfferTab.Cv;

    public bool IsFilesTab => Tab == OfferTab.Files;

    public bool IsHistoryTab => Tab == OfferTab.History;

    /// <summary>The history load running in the background (tests wait for it).</summary>
    internal Task HistoryTask { get; private set; } = Task.CompletedTask;

    [RelayCommand]
    private void ShowTab(OfferTab tab) => Tab = tab;

    partial void OnTabChanged(OfferTab value)
    {
        RefreshTabs();
        HistoryTask = ShowHistoryAsync();
    }

    partial void OnDraftChanged(CvDraft? value) => RefreshTabs();

    partial void OnFoldersChanged(IReadOnlyList<FolderRow> value) => RefreshTabs();

    private List<OfferTabItem> CreateTabs()
    {
        var tabs = Enum.GetValues<OfferTab>().Select(tab => new OfferTabItem(tab)).ToList();
        Describe(tabs);
        return tabs;
    }

    private void RefreshTabs() => Describe(Tabs);

    /// <summary>A tab says what waits in it: a CV draft to review, the number of files.</summary>
    private void Describe(IReadOnlyList<OfferTabItem> tabs)
    {
        var count = Folders.Sum(folder => folder.Files.Count);
        foreach (var tab in tabs)
        {
            tab.Title = tab.Tab switch
            {
                OfferTab.Cv => Texts.Get(Draft is null ? "offers.tab.Cv" : "offers.tab.CvDraft"),
                OfferTab.Files when count > 0 => Texts.Format("offers.tab.FilesCount", count),
                _ => Texts.Get($"offers.tab.{tab.Tab}"),
            };
            tab.IsSelected = tab.Tab == Tab;
        }
    }

    /// <summary>The filters, the board and Refresh, in a panel under the search.</summary>
    [ObservableProperty]
    public partial bool IsMenuOpen { get; set; }

    [RelayCommand]
    private void ToggleMenu() => IsMenuOpen = !IsMenuOpen;

    /// <summary>The button of the panel; it says how many filters are on.</summary>
    public string MenuText => ActiveFilters() is { Count: > 0 } active ? Texts.Format("offers.menuFilters", active.Count) : Texts.Get("offers.menu");

    public bool HasFilters => ActiveFilters().Count > 0;

    /// <summary>The filters that are on, shown also while the panel is closed: a short list is never a riddle.</summary>
    public string? FilterText => ActiveFilters() is { Count: > 0 } active ? Texts.Format("offers.filtersOn", string.Join(", ", active)) : null;

    private List<string> ActiveFilters()
    {
        var active = new List<string>();
        if (StageFilter is { Value: not null } stage)
        {
            active.Add(stage.Label);
        }

        if (WorkModeFilter is { Value: not null } mode)
        {
            active.Add(mode.Label);
        }

        if (InProgressOnly)
        {
            active.Add(Texts.Get("offers.inProgress"));
        }

        if (FollowUpOnly)
        {
            active.Add(Texts.Get("offers.followUpOnly"));
        }

        return active;
    }

    [RelayCommand]
    private void ClearFilters()
    {
        StageFilter = StageFilters.Count > 0 ? StageFilters[0] : null;
        WorkModeFilter = WorkModeFilters[0];
        InProgressOnly = false;
        FollowUpOnly = false;
    }

    /// <summary>The earliest reminder that is not done, always shown with the stage.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(NextReminderText))]
    public partial ReminderRow? NextReminder { get; set; }

    public string NextReminderText => NextReminder switch
    {
        null => Texts.Get("offers.noReminder"),
        { Overdue: true } next => Texts.Format("offers.reminderOverdue", next.When, next.Text),
        { } next => $"{next.When}, {next.Text}",
    };

    /// <summary>The list of reminders and the form of a new one, opened by a button.</summary>
    [ObservableProperty]
    public partial bool IsRemindersOpen { get; set; }

    [RelayCommand]
    private void ToggleReminders() => IsRemindersOpen = !IsRemindersOpen;

    /// <summary>
    /// The form of a new reminder belongs to one offer: what was typed for the previous one is put aside, and what was typed
    /// for this one before comes back.
    /// </summary>
    private void RestoreNewReminder(Guid offer)
    {
        if (_newReminderOf == offer)
        {
            return;
        }

        if (_newReminderOf is { } previous)
        {
            _newReminders.Remove(previous);
            if (!string.IsNullOrWhiteSpace(NewReminderText))
            {
                _newReminders[previous] = (NewReminderText, NewReminderDate);
            }
        }

        _newReminderOf = offer;
        var typed = _newReminders.TryGetValue(offer, out var kept);
        NewReminderText = typed ? kept.Text : string.Empty;
        NewReminderDate = typed ? kept.Date : DateTime.Today.AddDays(7);
        IsRemindersOpen = typed;
    }

    private void ForgetNewReminders()
    {
        _newReminders.Clear();
        _newReminderOf = null;
        NewReminderText = string.Empty;
        IsRemindersOpen = false;
    }

    /// <summary>The language of the main CV that goes with the offer: the offer's CV language, else the app's.</summary>
    private string MainCvLanguage => (Detail?.Offer.CvLanguage ?? CultureInfo.CurrentUICulture.TwoLetterISOLanguageName)
        .StartsWith("pl", StringComparison.OrdinalIgnoreCase) ? "pl" : "en";

    public string AddMainCvText => MainCvText(MainCvLanguage);

    internal static string MainCvText(string language) => Texts.Format("files.addMainCv", language.ToUpperInvariant());

    /// <summary>The stages the selected offer went through, the newest first.</summary>
    [ObservableProperty]
    public partial IReadOnlyList<StageChangeRow> StageHistory { get; set; } = [];

    /// <summary>Why the history is not shown.</summary>
    [ObservableProperty]
    public partial string? HistoryMessage { get; set; }

    /// <summary>Reads the history while its tab is open (the API keeps it, so only with a connection).</summary>
    private async Task ShowHistoryAsync()
    {
        if (history is null || !IsHistoryTab || Detail is not { } shown)
        {
            return;
        }

        var version = _detailVersion;
        var request = ++_historyVersion;
        if (!network.IsOnline)
        {
            StageHistory = [];
            HistoryMessage = Texts.Get("offers.historyOffline");
            return;
        }

        try
        {
            var changes = await history.GetHistoryAsync(shown.Offer.Id, CancellationToken.None);
            if (IsCurrent(version) && request == _historyVersion)
            {
                StageHistory = [.. changes.OrderByDescending(change => change.ChangedAt).Select(ToRow)];
                HistoryMessage = null;
            }
        }
        catch (Exception failure) when (failure is ApiUnavailableException or ApiRejectedException or OfferNotFoundException)
        {
            if (IsCurrent(version) && request == _historyVersion)
            {
                HistoryMessage = Texts.Get("offers.historyUnavailable");
            }
        }
        catch (SessionExpiredException)
        {
            await EndSessionAsync(CancellationToken.None);
        }
    }

    private StageChangeRow ToRow(StageChange change) => new(
        OfferFormat.Date(change.ChangedAt),
        change.From is { } from ? $"{StageName(from)} → {StageName(change.To)}" : StageName(change.To),
        string.IsNullOrWhiteSpace(change.Note) ? null : change.Note);

    private string StageName(StageId stage) => _stages.GetValueOrDefault(stage)?.Label(CultureInfo.CurrentUICulture) ?? stage.ToString();
}
