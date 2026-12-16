using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Jmac.Desktop.Core.Accounts;
using Jmac.Desktop.Core.Cvs;
using Jmac.Desktop.Core.Files;
using Jmac.Desktop.Core.Offers;
using Jmac.Desktop.Core.Platform;
using Jmac.Desktop.Core.Resources;
using Jmac.Desktop.Core.Sync;
using Jmac.Desktop.Core.Users;
using Jmac.SharedKernel.Text;

namespace Jmac.Desktop.Core.ViewModels;

public enum OfferSort
{
    Applied,
    Title,
    Company,
    Stage,
    Updated,
}

/// <summary>One row of the offer list; <see cref="Waiting"/> when a change of it was not sent yet.</summary>
public sealed record OfferRow(OfferSummary Offer, string StageLabel, string StageColor, string Applied, string? Salary, bool Waiting = false, bool FollowUp = false)
{
    public string Title => Offer.Title;

    public string Company => Offer.Company;

    public string? Location => Offer.Location;

    /// <summary>What a screen reader says for the row.</summary>
    public string AccessibleName => string.Join(
        ", ",
        new[] { Title, Company, Location, StageLabel, Applied, Waiting ? Texts.Get("offers.waitingRow") : null, FollowUp ? Texts.Get("followUps.row") : null }
            .Where(part => !string.IsNullOrEmpty(part)));
}

/// <summary>A reminder of the selected offer as the details list it.</summary>
public sealed record ReminderRow(Guid Id, string When, string Text, bool Done, bool Overdue = false)
{
    public bool Open => !Done;

    public string AccessibleName => Done ? $"{When}, {Text}, {Texts.Get("reminders.done")}" : $"{When}, {Text}";
}

/// <summary>A file of the selected offer: its name, where it is and whether it is on the server.</summary>
public sealed record FileRow(string Name, string Path, string State)
{
    public string AccessibleName => $"{Name}, {State}";
}

/// <summary>A folder of the selected offer with its files.</summary>
public sealed record FolderRow(Guid Id, string Name, string Path, bool LocalOnly, IReadOnlyList<FileRow> Files, FolderKind Kind = FolderKind.Custom)
{
    public bool IsEmpty => Files.Count == 0;

    /// <summary>What a screen reader says for the folder's "only on this computer" box.</summary>
    public string LocalOnlyAccessibleName => $"{Name}, {Texts.Get("files.localOnly")}";
}

/// <summary>An offer moved on the board to another stage.</summary>
public sealed record BoardMove(OfferRow Card, StageId To);

/// <summary>A column of the board: a stage with its offers.</summary>
public sealed record BoardColumn(StageId Stage, string Label, string Color, IReadOnlyList<OfferRow> Cards)
{
    public string Header => $"{Label} ({Cards.Count})";

    public bool IsEmpty => Cards.Count == 0;
}

/// <summary>The match of the selected offer, as the details panel shows it.</summary>
public sealed record MatchView(string Score, string? Matched, string? Missing);

/// <summary>A column header: its text (with the sort direction) and what a screen reader says.</summary>
public sealed record ColumnHeader(string Text, string Description);

/// <summary>The selected offer as the details panel shows it.</summary>
public sealed record OfferDetailView(
    OfferDetail Detail,
    string WorkMode,
    string? Salary,
    string Applied,
    string? Expires)
{
    public OfferSummary Offer => Detail.Summary;

    public bool HasLink => Offer.SourceUrl is not null;

    public bool HasCv => Detail.CvLabel is not null;

    public bool HasNotes => !string.IsNullOrWhiteSpace(Detail.Notes);

    /// <summary>The CV the offer goes with, or that none was chosen.</summary>
    public string Cv => Detail.CvLabel ?? Texts.Get("offerCv.notChosen");
}

/// <summary>
/// The offer list: the local copy (works offline), kept in sync with the API (changes made here are sent,
/// the server's changes pulled); search, filters and sorting run in memory (instant for thousands of
/// offers, and case-insensitive with Polish letters). Stage changes are made here at once and sent by the
/// sync; the details panel reads the latest version from the API unless a change of the offer waits, and
/// shows the offer's folders and files in the working folder.
/// </summary>
public sealed partial class OffersViewModel(
    IOfferStore store,
    OfferSync sync,
    IPendingChanges queue,
    IOfferClient client,
    INetworkStatus network,
    INavigator navigator,
    IAuthService auth,
    IDesktopShell shell,
    IOfferFiles files,
    MainCvs mainCvs,
    FollowUps? followUps = null,
    IOfferMatching? matching = null,
    WebApp? webApp = null,
    FollowUpNotifier? notifier = null,
    IReminderStore? reminders = null,
    ICvClient? cvs = null,
    ICvDraftClient? drafts = null,
    IOfferHistory? history = null) : ObservableObject
{
    private IReadOnlyList<OfferSummary> _all = [];
    private HashSet<Guid> _waiting = [];
    private Dictionary<StageId, Stage> _stages = [];
    private bool _settingStage;
    private bool _keepDetail;
    private Guid? _pendingSelection;

    // Each selection gets a new number; a details answer or stage change of an older selection only updates
    // the local copy, never the panel of the offer selected now.
    private int _detailVersion;

    // The account the list was last shown for (the view model lives as long as the app).
    private string? _shownFor;

    /// <summary>
    /// What went wrong with changes made here (dropped duplicates, refusals, deletions). It stays in the status
    /// until the user refreshes or changes something, so a sync in the background never hides it.
    /// </summary>
    private string? _problems;

    public ObservableCollection<OfferRow> Offers { get; } = [];

    [ObservableProperty]
    public partial IReadOnlyList<Choice<StageId?>> StageFilters { get; set; } = [];

    [ObservableProperty]
    public partial IReadOnlyList<Choice<StageId>> Stages { get; set; } = [];

    public IReadOnlyList<Choice<WorkMode?>> WorkModeFilters { get; } =
    [
        new(null, Texts.Get("offers.allWorkModes")),
        .. Enum.GetValues<WorkMode>().Where(m => m != WorkMode.Unknown).Select(m => new Choice<WorkMode?>(m, OfferFormat.WorkMode(m))),
    ];

    [ObservableProperty]
    public partial string Search { get; set; } = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(FilterText), nameof(MenuText), nameof(HasFilters))]
    public partial Choice<StageId?>? StageFilter { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(FilterText), nameof(MenuText), nameof(HasFilters))]
    public partial Choice<WorkMode?>? WorkModeFilter { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(FilterText), nameof(MenuText), nameof(HasFilters))]
    public partial bool InProgressOnly { get; set; }

    /// <summary>Only the offers that wait for a follow-up.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(FilterText), nameof(MenuText), nameof(HasFilters))]
    public partial bool FollowUpOnly { get; set; }

    /// <summary>"3 offers wait for your follow-up", or null.</summary>
    [ObservableProperty]
    public partial string? FollowUpText { get; set; }

    /// <summary>The board instead of the list.</summary>
    [ObservableProperty]
    public partial bool IsBoard { get; set; }

    /// <summary>The board: one column per stage, with the offers the filters show.</summary>
    public ObservableCollection<BoardColumn> Columns { get; } = [];

    /// <summary>The newest CV draft Claude prepared for the selected offer, waiting for the user's review; null when none.</summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ReviewDraftCommand))]
    public partial CvDraft? Draft { get; set; }

    /// <summary>What the draft panel says (how many drafts wait, and since when).</summary>
    [ObservableProperty]
    public partial string? DraftText { get; set; }

    /// <summary>The match of the selected offer, once checked.</summary>
    [ObservableProperty]
    public partial MatchView? Match { get; set; }

    [ObservableProperty]
    public partial bool IsMatching { get; set; }

    /// <summary>The offers that wait for a follow-up now.</summary>
    private IReadOnlySet<Guid> _followUps = new HashSet<Guid>();

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(TitleColumn), nameof(CompanyColumn), nameof(StageColumn), nameof(AppliedColumn))]
    public partial OfferSort SortBy { get; set; } = OfferSort.Applied;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(TitleColumn), nameof(CompanyColumn), nameof(StageColumn), nameof(AppliedColumn))]
    public partial bool SortDescending { get; set; } = true;

    public ColumnHeader TitleColumn => Header(OfferSort.Title, "offers.column.title");

    public ColumnHeader CompanyColumn => Header(OfferSort.Company, "offers.column.company");

    public ColumnHeader StageColumn => Header(OfferSort.Stage, "offers.column.stage");

    public ColumnHeader AppliedColumn => Header(OfferSort.Applied, "offers.column.applied");

    [ObservableProperty]
    public partial string CountText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial bool IsRefreshing { get; set; }

    /// <summary>Offline, server unavailable or an error of the last action.</summary>
    [ObservableProperty]
    public partial string? Status { get; set; }

    [ObservableProperty]
    public partial OfferRow? Selected { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasDetail), nameof(AddMainCvText))]
    public partial OfferDetailView? Detail { get; set; }

    [ObservableProperty]
    public partial Choice<StageId>? DetailStage { get; set; }

    [ObservableProperty]
    public partial bool IsDetailBusy { get; set; }

    [ObservableProperty]
    public partial string? DetailMessage { get; set; }

    public bool HasDetail => Detail is not null;

    /// <summary>The selected offer's folders and files (empty until the offer has its folder on disk).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasFolders), nameof(HasCvFolder))]
    public partial IReadOnlyList<FolderRow> Folders { get; set; } = [];

    /// <summary>The selected offer's folder in the working folder.</summary>
    [ObservableProperty]
    public partial string? OfferFolderPath { get; set; }

    public bool HasFolders => Folders.Count > 0;

    /// <summary>The offer has a CV folder (the main CV is copied there).</summary>
    public bool HasCvFolder => Folders.Any(f => f.Kind == FolderKind.Cv);

    /// <summary>The details load or stage change running in the background (tests wait for it).</summary>
    internal Task DetailTask { get; private set; } = Task.CompletedTask;

    /// <summary>Shows the local copy at once, then refreshes it from the API when online.</summary>
    [RelayCommand]
    private async Task LoadAsync(CancellationToken cancellationToken)
    {
        // Another account on this computer: nothing of the previous one stays on screen.
        var account = auth.Current is { } current ? LocalAccountData.Key(current) : null;
        if (account != _shownFor)
        {
            Clear();
            _shownFor = account;
        }

        await ShowLocalAsync(cancellationToken);
        await SyncAndShowAsync(userAsked: false, cancellationToken);
        if (Detail is { } shown)
        {
            // The sync may have brought reminders made elsewhere.
            await ShowRemindersAsync(shown.Offer.Id);
        }

        await NotifyFollowUpsAsync(cancellationToken);
    }

    /// <summary>A system notification for offers that became due for a follow-up (after the sync: on the latest data).</summary>
    private async Task NotifyFollowUpsAsync(CancellationToken cancellationToken)
    {
        if (notifier is null || _shownFor is null)
        {
            return;
        }

        try
        {
            await notifier.NotifyAsync(cancellationToken);
        }
        catch (Exception exception) when (exception is not (OperationCanceledException or OutOfMemoryException))
        {
            // A notification that cannot be shown never breaks the list: the reminders stay marked in it.
        }
    }

    /// <summary>Sends the changes made here and pulls the server's; offline it says what waits.</summary>
    [RelayCommand]
    private Task RefreshAsync(CancellationToken cancellationToken) => SyncAndShowAsync(userAsked: true, cancellationToken);

    /// <summary>A sync the user asked for (Refresh, F5) or one in the background (showing the page, the timer).</summary>
    private async Task SyncAndShowAsync(bool userAsked, CancellationToken cancellationToken)
    {
        // One refresh at a time (the page loads on appearing, F5, the button and the timer refresh too).
        if (IsRefreshing)
        {
            return;
        }

        IsRefreshing = true;
        try
        {
            var result = await sync.SyncAsync(cancellationToken);
            await ShowLocalAsync(cancellationToken);
            ShowResult(result, userAsked);
            if (Detail is { } shown)
            {
                await ShowFilesAsync(shown.Offer.Id, _detailVersion);
            }
        }
        catch (ApiRejectedException)
        {
            ShowProblem(Texts.Get("offers.refused"));
        }
        catch (SessionExpiredException)
        {
            await EndSessionAsync(cancellationToken);
        }
        finally
        {
            IsRefreshing = false;
        }
    }

    /// <summary>
    /// What the user should know after a sync: problems first, then what still waits. New problems replace the
    /// ones shown; a sync without problems clears them only when the user asked for it.
    /// </summary>
    private void ShowResult(SyncResult result, bool userAsked)
    {
        var problems = result.Problems.Select(problem => problem.Kind switch
        {
            SyncProblemKind.Duplicate => Texts.Format("sync.duplicate", problem.Title),
            SyncProblemKind.Deleted => Texts.Format("sync.deleted", problem.Title),
            SyncProblemKind.FileConflict => Texts.Format("sync.fileConflict", problem.Title),
            SyncProblemKind.FileRefused => Texts.Format("sync.fileRefused", problem.Title),
            SyncProblemKind.CvPdf => Texts.Format("sync.cvPdf", problem.Title),
            _ => Texts.Format("sync.refused", problem.Title),
        }).ToList();
        if (problems.Count > 0)
        {
            _problems = string.Join(" ", problems);
        }
        else if (userAsked)
        {
            _problems = null;
        }

        var connection = result.Outcome switch
        {
            SyncOutcome.Offline => result.Waiting > 0 ? Texts.Format("sync.offlineWaiting", result.Waiting) : Texts.Get("offers.offline"),
            SyncOutcome.Unavailable => result.Waiting > 0 ? Texts.Format("sync.unavailableWaiting", result.Waiting) : Texts.Get("offers.unavailable"),
            _ => null,
        };
        string?[] parts = [_problems, connection];
        Status = parts.Any(p => p is not null) ? string.Join(" ", parts.Where(p => p is not null)) : null;
    }

    /// <summary>Shows a problem that stays until the user refreshes or changes something.</summary>
    private void ShowProblem(string problem)
    {
        _problems = problem;
        Status = problem;
    }

    /// <summary>Sorts by the column; the same column again reverses the order.</summary>
    [RelayCommand]
    private void Sort(OfferSort column)
    {
        if (SortBy == column)
        {
            SortDescending = !SortDescending;
        }
        else
        {
            SortBy = column;
            SortDescending = column is OfferSort.Applied or OfferSort.Updated;
        }

        ApplyFilter();
    }

    [RelayCommand]
    private Task NewOfferAsync() => navigator.ShowNewOfferAsync();

    /// <summary>Opens a file with its app (one gone meanwhile: the list is read again).</summary>
    [RelayCommand]
    private Task OpenFileAsync(FileRow? file) => file is null ? Task.CompletedTask : OpenPathAsync(file.Path, File.Exists(file.Path));

    /// <summary>Opens the offer's folder in Explorer / Finder.</summary>
    [RelayCommand]
    private Task OpenOfferFolderAsync() => OfferFolderPath is { } path ? OpenPathAsync(path, Directory.Exists(path)) : Task.CompletedTask;

    private async Task OpenPathAsync(string path, bool exists)
    {
        if (exists)
        {
            await shell.OpenPathAsync(path);
            return;
        }

        if (Detail is { } shown)
        {
            ShowMessage(_detailVersion, "files.missing");
            await ShowFilesAsync(shown.Offer.Id, _detailVersion);
        }
    }

    /// <summary>
    /// Copies the PDF of the main CV in a language ("pl" or "en"; none: the offer's) into the offer's CV folder, like the
    /// old app did for a new offer; the next sync sends it.
    /// </summary>
    [RelayCommand]
    private async Task AddMainCvAsync(string? language)
    {
        if (Detail is not { } shown)
        {
            return;
        }

        language ??= MainCvLanguage;
        var version = _detailVersion;
        if (Folders.FirstOrDefault(f => f.Kind == FolderKind.Cv) is not { } cvFolder)
        {
            ShowMessage(version, "files.noCvFolder");
            return;
        }

        if (!network.IsOnline)
        {
            ShowMessage(version, "files.mainCvOffline");
            return;
        }

        try
        {
            IsDetailBusy = true;
            var copied = await mainCvs.CopyToAsync(language, cvFolder.Path, CancellationToken.None);
            ShowMessage(version, copied is null ? "files.noMainCv" : "files.mainCvAdded");
            await ShowFilesAsync(shown.Offer.Id, version);
        }
        catch (Exception failure) when (failure is ApiUnavailableException or ApiRejectedException or IOException or UnauthorizedAccessException)
        {
            ShowMessage(version, "files.mainCvFailed");
        }
        catch (SessionExpiredException)
        {
            await EndSessionAsync(CancellationToken.None);
        }
        finally
        {
            if (IsCurrent(version))
            {
                IsDetailBusy = false;
            }
        }
    }

    /// <summary>Keeps a folder only on this computer, or syncs it again.</summary>
    [RelayCommand]
    private async Task ToggleLocalOnlyAsync(FolderRow? folder)
    {
        if (folder is null || Detail is not { } shown)
        {
            return;
        }

        await files.SetLocalOnlyAsync(folder.Id, !folder.LocalOnly, CancellationToken.None);
        await ShowFilesAsync(shown.Offer.Id, _detailVersion);
    }

    /// <summary>The offer's folders and files on disk, for the offer selected now.</summary>
    private async Task ShowFilesAsync(Guid id, int version)
    {
        var view = await files.GetAsync(id, CancellationToken.None);
        if (!IsCurrent(version))
        {
            return;
        }

        OfferFolderPath = view.Path;
        Folders = [.. view.Folders.Select(folder => new FolderRow(
            folder.Id,
            folder.Name,
            folder.Path,
            folder.LocalOnly,
            [.. folder.Files.Select(file => new FileRow(file.Name, file.Path, Texts.Get($"files.state.{file.State}")))],
            folder.Kind))];
    }

    [RelayCommand]
    private async Task OpenLinkAsync()
    {
        if (Detail?.Offer.SourceUrl is { } link && Uri.TryCreate(link, UriKind.Absolute, out var url)
            && (url.Scheme == Uri.UriSchemeHttps || url.Scheme == Uri.UriSchemeHttp))
        {
            await shell.OpenAsync(url);
        }
    }

    [RelayCommand]
    private async Task CopyLinkAsync()
    {
        if (Detail?.Offer.SourceUrl is { } link)
        {
            await shell.CopyAsync(link);
            DetailMessage = Texts.Get("offers.linkCopied");
        }
    }

    /// <summary>Selects an offer once the list shows it (after adding one).</summary>
    public void SelectWhenShown(Guid id)
    {
        _pendingSelection = id;
        if (Offers.FirstOrDefault(row => row.Offer.Id == id) is { } row)
        {
            Selected = row;
            _pendingSelection = null;
        }
    }

    partial void OnSearchChanged(string value) => ApplyFilter();

    partial void OnStageFilterChanged(Choice<StageId?>? value) => ApplyFilter();

    partial void OnWorkModeFilterChanged(Choice<WorkMode?>? value) => ApplyFilter();

    partial void OnInProgressOnlyChanged(bool value) => ApplyFilter();

    partial void OnFollowUpOnlyChanged(bool value) => ApplyFilter();

    partial void OnIsBoardChanged(bool value) => ApplyFilter();

    partial void OnSelectedChanged(OfferRow? value)
    {
        if (_keepDetail && value is not null)
        {
            return;
        }

        var version = ++_detailVersion;
        if (value is null)
        {
            Detail = null;
            DetailMessage = null;
            IsDetailBusy = false;
            return;
        }

        DetailTask = LoadDetailAsync(value.Offer.Id, version);
    }

    partial void OnDetailStageChanged(Choice<StageId>? value)
    {
        if (!_settingStage && value is not null && Detail is { } detail && value.Value != detail.Offer.Stage)
        {
            DetailTask = ChangeStageAsync(detail, value.Value, _detailVersion);
        }
    }

    private async Task ShowLocalAsync(CancellationToken cancellationToken)
    {
        var stages = await store.GetStagesAsync(cancellationToken);
        _stages = stages.ToDictionary(s => s.Id);
        var culture = CultureInfo.CurrentUICulture;
        var ordered = stages.OrderBy(s => s.SortPriority).ToList();
        if (Stages.Count != ordered.Count)
        {
            Stages = [.. ordered.Select(s => new Choice<StageId>(s.Id, s.Label(culture)))];
            StageFilters = [new(null, Texts.Get("offers.allStages")), .. ordered.Select(s => new Choice<StageId?>(s.Id, s.Label(culture)))];
        }

        _waiting = (await queue.GetAsync(cancellationToken)).Select(c => c.OfferId).ToHashSet();
        _all = await store.GetOffersAsync(cancellationToken);
        _followUps = followUps is null ? new HashSet<Guid>() : await followUps.DueAsync(_all, cancellationToken);
        FollowUpText = _followUps.Count > 0 ? Texts.Format("followUps.count", _followUps.Count) : null;
        ApplyFilter();
    }

    private void ApplyFilter()
    {
        // The same rule as the API's search: lower case without diacritics, whatever the system language.
        static bool Contains(string? text, string term) => SearchText.Contains(text, term);

        var term = Search.Trim();
        var matches = _all.Where(o =>
            (term.Length == 0 || Contains(o.Title, term) || Contains(o.Company, term) || Contains(o.Location, term) || Contains(o.SourceUrl, term))
            && (StageFilter?.Value is not { } stage || o.Stage == stage)
            && (WorkModeFilter?.Value is not { } mode || o.WorkMode == mode)
            && (!InProgressOnly || (_stages.TryGetValue(o.Stage, out var s) && s.IsActivePipeline))
            && (!FollowUpOnly || _followUps.Contains(o.Id)));

        var rows = Order(matches).Select(ToRow).ToList();
        ShowBoard(rows);
        var selectedId = _pendingSelection ?? Selected?.Offer.Id;
        Offers.Clear();
        foreach (var row in rows)
        {
            Offers.Add(row);
        }

        CountText = Texts.Format("offers.count", rows.Count, _all.Count);

        // The selection survives filtering and refreshing while the offer is listed; the same offer keeps
        // its details panel as it is.
        var reselect = selectedId is { } id ? rows.FirstOrDefault(row => row.Offer.Id == id) : null;
        if (reselect is not null && reselect.Offer.Id == _pendingSelection)
        {
            _pendingSelection = null;
        }

        _keepDetail = reselect is not null && reselect.Offer.Id == Selected?.Offer.Id;
        try
        {
            Selected = reselect;
        }
        finally
        {
            _keepDetail = false;
        }
    }

    /// <summary>By the chosen column; offers equal in it are newest first, then by ID, so the order is stable.</summary>
    /// <summary>The board's columns in the order of the stages (sort priority), with the offers the filters show.</summary>
    private void ShowBoard(IReadOnlyList<OfferRow> rows)
    {
        Columns.Clear();
        if (!IsBoard)
        {
            return;
        }

        foreach (var stage in _stages.Values.OrderBy(s => (int)s.Id))
        {
            Columns.Add(new BoardColumn(stage.Id, stage.Label(CultureInfo.CurrentUICulture), stage.Color, [.. rows.Where(r => r.Offer.Stage == stage.Id)]));
        }
    }

    /// <summary>Moves an offer to another stage from the board (drag and drop, or the move buttons).</summary>
    [RelayCommand]
    private async Task MoveAsync(BoardMove? move)
    {
        if (move is null || move.Card.Offer.Stage == move.To)
        {
            return;
        }

        try
        {
            await sync.ChangeStageLocallyAsync(move.Card.Offer.Id, move.To, CancellationToken.None);
            await ShowLocalAsync(CancellationToken.None);
            var result = await sync.SyncAsync(CancellationToken.None);
            await ShowLocalAsync(CancellationToken.None);
            ShowResult(result, userAsked: true);
        }
        catch (OfferNotFoundException)
        {
            await OfferDeletedAsync(move.Card.Offer.Id);
        }
        catch (ApiRejectedException)
        {
            ShowProblem(Texts.Get("offers.refused"));
        }
        catch (SessionExpiredException)
        {
            await EndSessionAsync(CancellationToken.None);
        }
    }

    /// <summary>Selects an offer from the board (its details show next to it).</summary>
    [RelayCommand]
    private void Select(OfferRow? card) => Selected = card;

    /// <summary>Moves a card one column left or right (the keyboard's way of dragging).</summary>
    [RelayCommand]
    private Task MoveLeftAsync(OfferRow? card) => MoveByAsync(card, -1);

    [RelayCommand]
    private Task MoveRightAsync(OfferRow? card) => MoveByAsync(card, 1);

    private Task MoveByAsync(OfferRow? card, int step)
    {
        if (card is null)
        {
            return Task.CompletedTask;
        }

        var stages = Columns.Select(c => c.Stage).ToList();
        var index = stages.IndexOf(card.Offer.Stage) + step;
        return index >= 0 && index < stages.Count ? MoveAsync(new BoardMove(card, stages[index])) : Task.CompletedTask;
    }

    /// <summary>The selected offer's reminders, the earliest first.</summary>
    public ObservableCollection<ReminderRow> Reminders { get; } = [];

    /// <summary>Whether this app keeps reminders (not in tests that leave them out).</summary>
    public bool HasReminderStore => reminders is not null;

    [ObservableProperty]
    public partial string NewReminderText { get; set; } = string.Empty;

    /// <summary>The day of a new reminder (a week from today by default); it comes at 9:00 that day.</summary>
    [ObservableProperty]
    public partial DateTime NewReminderDate { get; set; } = DateTime.Today.AddDays(7);

    [ObservableProperty]
    public partial string? ReminderMessage { get; set; }

    /// <summary>Adds a reminder to the selected offer (saved here at once, sent with the next sync).</summary>
    [RelayCommand]
    private async Task AddReminderAsync()
    {
        if (reminders is null || Detail is not { } shown)
        {
            return;
        }

        var text = NewReminderText.Trim();
        if (text.Length is 0 or > Reminder.MaxTextLength)
        {
            ReminderMessage = Texts.Format("reminders.invalid", Reminder.MaxTextLength);
            return;
        }

        var due = new DateTimeOffset(DateTime.SpecifyKind(NewReminderDate.Date.AddHours(9), DateTimeKind.Local));
        try
        {
            await sync.AddReminderLocallyAsync(shown.Offer.Id, due, text, CancellationToken.None);
        }
        catch (OfferNotFoundException)
        {
            ReminderMessage = Texts.Get("offers.deleted");
            return;
        }

        NewReminderText = string.Empty;
        ReminderMessage = null;
        await ShowRemindersAsync(shown.Offer.Id);
    }

    /// <summary>Marks a reminder done (it stays in the list, crossed out).</summary>
    [RelayCommand]
    private async Task CompleteReminderAsync(ReminderRow? row)
    {
        if (reminders is null || row is null || Detail is not { } shown)
        {
            return;
        }

        await sync.CompleteReminderLocallyAsync(row.Id, CancellationToken.None);
        await ShowRemindersAsync(shown.Offer.Id);
    }

    private async Task ShowRemindersAsync(Guid offerId)
    {
        if (reminders is null)
        {
            return;
        }

        var rows = (await reminders.GetForOfferAsync(offerId, CancellationToken.None))
            .Select(r => new ReminderRow(r.Id, OfferFormat.Date(r.DueAt), r.Text, r.IsDone, !r.IsDone && r.DueAt < DateTimeOffset.Now))
            .ToList();
        if (Detail?.Offer.Id != offerId)
        {
            return;
        }

        Reminders.Clear();
        foreach (var row in rows)
        {
            Reminders.Add(row);
        }

        NextReminder = rows.FirstOrDefault(row => row.Open);
    }

    /// <summary>The saved CVs the selected offer can go with.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasCvChoices))]
    public partial IReadOnlyList<OfferCvChoice> CvChoices { get; set; } = [];

    public bool HasCvChoices => CvChoices.Count > 0;

    /// <summary>The CV picked in the list, used once the user confirms it.</summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(UseCvCommand))]
    public partial OfferCvChoice? CvChoice { get; set; }

    /// <summary>What happened to the choice, or why no CV can be chosen now.</summary>
    [ObservableProperty]
    public partial string? CvMessage { get; set; }

    /// <summary>The selected offer goes with the picked CV; its PDF is put into the offer's CV folder.</summary>
    [RelayCommand(CanExecute = nameof(CanUseCv))]
    private Task UseCvAsync() => CvChoice?.Cv is { } chosen ? SetCvAsync(chosen) : Task.CompletedTask;

    private bool CanUseCv() => CvChoice?.Cv is not null;

    /// <summary>The selected offer goes with no CV; the files in its CV folder stay.</summary>
    [RelayCommand]
    private Task RemoveCvAsync() => SetCvAsync(null);

    /// <summary>Saved here at once (also offline) and sent right away when online, like a stage change.</summary>
    private async Task SetCvAsync(OfferCv? cv)
    {
        if (Detail is not { } shown)
        {
            return;
        }

        var id = shown.Offer.Id;
        var version = _detailVersion;
        IsDetailBusy = true;
        CvMessage = null;
        try
        {
            var local = await sync.SetCvLocallyAsync(id, cv, CancellationToken.None);
            if (IsCurrent(version))
            {
                ShowDetail(local);
                CvChoice = null;
            }

            await ShowLocalAsync(CancellationToken.None);
            var result = await sync.SyncAsync(CancellationToken.None);
            await ShowLocalAsync(CancellationToken.None);
            ShowResult(result, userAsked: true);
            if (await store.GetOfferAsync(id, CancellationToken.None) is { } current && IsCurrent(version))
            {
                ShowDetail(current);
                CvMessage = Texts.Get(CvMessageKey(result, id, cv));
                await ShowFilesAsync(id, version);
            }
        }
        catch (OfferNotFoundException)
        {
            await OfferDeletedAsync(id);
        }
        catch (ApiRejectedException)
        {
            // The choice is saved here; the server refused the sync that followed it.
            ShowProblem(Texts.Get("offers.refused"));
        }
        catch (SessionExpiredException)
        {
            await EndSessionAsync(CancellationToken.None);
        }
        finally
        {
            if (IsCurrent(version))
            {
                IsDetailBusy = false;
            }
        }
    }

    private string CvMessageKey(SyncResult result, Guid id, OfferCv? cv)
    {
        bool Problem(SyncProblemKind kind) => result.Problems.Any(p => p.OfferId == id && p.Kind == kind);
        if (Problem(SyncProblemKind.Refused))
        {
            return "offerCv.refused";
        }

        if (_waiting.Contains(id))
        {
            return "offerCv.waiting";
        }

        if (cv is null)
        {
            return "offerCv.cleared";
        }

        return Problem(SyncProblemKind.CvPdf) ? "offerCv.pdfFailed" : "offerCv.saved";
    }

    /// <summary>The CVs the offer shown now can go with (without them the rest of the details still works).</summary>
    private async Task ShowCvChoicesAsync(OfferDetail offer, int version)
    {
        if (cvs is null || !network.IsOnline)
        {
            return;
        }

        try
        {
            var choices = OfferCvs.Choices(await cvs.GetCvsAsync(CancellationToken.None), offer.Summary.Id, offer.Summary.CvLanguage);
            if (IsCurrent(version))
            {
                CvChoices = choices;
                CvMessage = choices.Count > 0 ? null : Texts.Get("offerCv.none");
            }
        }
        catch (Exception failure) when (failure is ApiUnavailableException or ApiRejectedException)
        {
            if (IsCurrent(version))
            {
                CvMessage = Texts.Get("offerCv.listError");
            }
        }
        catch (SessionExpiredException)
        {
            await EndSessionAsync(CancellationToken.None);
        }
    }

    /// <summary>Puts the follow-up reminder of the selected offer off for a week.</summary>
    [RelayCommand]
    private async Task SnoozeFollowUpAsync()
    {
        if (followUps is null || Detail is not { } shown)
        {
            return;
        }

        await followUps.SnoozeAsync(shown.Offer.Id, CancellationToken.None);
        await ShowLocalAsync(CancellationToken.None);
    }

    /// <summary>Checks how well the profile matches the selected offer (the server's AI; never on its own: it counts against the daily quota).</summary>
    [RelayCommand]
    private async Task CheckMatchAsync()
    {
        if (matching is null || Detail is not { } shown)
        {
            return;
        }

        var version = _detailVersion;
        if (!network.IsOnline)
        {
            ShowMessage(version, "match.offline");
            return;
        }

        IsMatching = true;
        try
        {
            var match = await matching.MatchAsync(shown.Offer.Id, CancellationToken.None);
            if (IsCurrent(version))
            {
                Match = new MatchView(
                    match.Score is { } score ? Texts.Format("match.score", score) : Texts.Get("match.noScore"),
                    match.Matched.Count > 0 ? Texts.Format("match.matched", string.Join(", ", match.Matched)) : null,
                    match.Missing.Count > 0 ? Texts.Format("match.missing", string.Join(", ", match.Missing)) : null);
            }
        }
        catch (ApiUnavailableException)
        {
            ShowMessage(version, "match.unavailable");
        }
        catch (ApiRejectedException)
        {
            ShowMessage(version, "match.refused");
        }
        catch (SessionExpiredException)
        {
            await EndSessionAsync(CancellationToken.None);
        }
        finally
        {
            IsMatching = false;
        }
    }

    /// <summary>Opens the newest CV draft of the selected offer in the web app, which shows what changes and saves it as a CV.</summary>
    [RelayCommand(CanExecute = nameof(HasDraft))]
    private async Task ReviewDraftAsync()
    {
        if (webApp is not null && Draft is { } draft)
        {
            await shell.OpenAsync(await webApp.TailorDraftPageAsync(draft.OfferId, draft.Id, CancellationToken.None));
        }
    }

    private bool HasDraft() => Draft is not null;

    /// <summary>
    /// The CV drafts Claude prepared for the offer (they are in the account, so only online). A failure only hides the panel:
    /// the drafts stay in the account and show up the next time.
    /// </summary>
    private async Task ShowDraftsAsync(Guid offerId, int version)
    {
        if (drafts is null)
        {
            return;
        }

        try
        {
            var waiting = await drafts.GetAsync(offerId, CancellationToken.None);
            if (IsCurrent(version) && waiting.Count > 0)
            {
                var newest = waiting.MaxBy(d => d.CreatedAt)!;
                Draft = newest;
                DraftText = Texts.Format("drafts.waiting", waiting.Count, OfferFormat.Date(newest.CreatedAt));
            }
        }
        catch (Exception failure) when (failure is ApiUnavailableException or ApiRejectedException)
        {
            // Not shown now; the draft waits in the account.
        }
        catch (SessionExpiredException)
        {
            await EndSessionAsync(CancellationToken.None);
        }
    }

    /// <summary>Opens the web app's page that tailors a CV to the selected offer.</summary>
    [RelayCommand]
    private async Task OpenTailorAsync()
    {
        if (webApp is not null && Detail is { } shown)
        {
            await shell.OpenAsync(await webApp.TailorPageAsync(shown.Offer.Id, CancellationToken.None));
        }
    }

    private IEnumerable<OfferSummary> Order(IEnumerable<OfferSummary> offers)
    {
        var text = StringComparer.Create(CultureInfo.CurrentCulture, ignoreCase: true);
        static DateTimeOffset Date(OfferSummary offer) => offer.AppliedAt ?? offer.CreatedAt;
        IOrderedEnumerable<OfferSummary> By<TKey>(Func<OfferSummary, TKey> key, IComparer<TKey>? comparer = null) =>
            SortDescending ? offers.OrderByDescending(key, comparer) : offers.OrderBy(key, comparer);

        var ordered = SortBy switch
        {
            OfferSort.Title => By(o => o.Title, text),
            OfferSort.Company => By(o => o.Company, text),
            OfferSort.Stage => By(o => _stages.TryGetValue(o.Stage, out var s) ? s.SortPriority : int.MaxValue),
            OfferSort.Updated => By(o => o.UpdatedAt),
            _ => By(Date),
        };
        return ordered.ThenByDescending(Date).ThenBy(o => o.Id);
    }

    private ColumnHeader Header(OfferSort column, string key)
    {
        var label = Texts.Get(key);
        if (SortBy != column)
        {
            return new ColumnHeader(label, label);
        }

        return SortDescending
            ? new ColumnHeader($"{label} ↓", Texts.Format("offers.sortedDescending", label))
            : new ColumnHeader($"{label} ↑", Texts.Format("offers.sortedAscending", label));
    }

    private OfferRow ToRow(OfferSummary offer)
    {
        var stage = _stages.GetValueOrDefault(offer.Stage);
        return new OfferRow(
            offer,
            stage?.Label(CultureInfo.CurrentUICulture) ?? offer.Stage.ToString(),
            stage?.Color ?? "#64748B",
            OfferFormat.Date(offer.AppliedAt ?? offer.CreatedAt),
            OfferFormat.Salary(offer),
            _waiting.Contains(offer.Id),
            _followUps.Contains(offer.Id));
    }

    private bool IsCurrent(int version) => version == _detailVersion;

    private async Task LoadDetailAsync(Guid id, int version)
    {
        DetailMessage = null;
        Folders = [];
        OfferFolderPath = null;
        Match = null;
        Draft = null;
        DraftText = null;
        Reminders.Clear();
        NextReminder = null;
        ReminderMessage = null;
        RestoreNewReminder(id);
        StageHistory = [];
        HistoryMessage = null;
        CvChoices = [];
        CvChoice = null;
        CvMessage = null;
        if (await store.GetOfferAsync(id, CancellationToken.None) is { } local && IsCurrent(version))
        {
            ShowDetail(local);
            await ShowRemindersAsync(id);
            await ShowCvChoicesAsync(local, version);
        }

        await ShowFilesAsync(id, version);
        await ShowHistoryAsync();

        if (!network.IsOnline || !IsCurrent(version) || _waiting.Contains(id))
        {
            return;
        }

        IsDetailBusy = true;
        try
        {
            var fresh = await client.GetOfferAsync(id, CancellationToken.None);
            await store.SaveAsync(fresh, CancellationToken.None);
            if (IsCurrent(version))
            {
                ShowDetail(fresh);
            }

            await ShowDraftsAsync(id, version);
        }
        catch (OfferNotFoundException)
        {
            await OfferDeletedAsync(id);
        }
        catch (Exception failure) when (failure is ApiUnavailableException or ApiRejectedException)
        {
            ShowMessage(version, "offers.detailOffline");
        }
        catch (SessionExpiredException)
        {
            await EndSessionAsync(CancellationToken.None);
        }
        finally
        {
            if (IsCurrent(version))
            {
                IsDetailBusy = false;
            }
        }
    }

    /// <summary>
    /// Changes the stage here at once (also offline) and queues it; when online it is sent right away. A
    /// conflict with a change made elsewhere is resolved by the sync: the later change wins.
    /// </summary>
    private async Task ChangeStageAsync(OfferDetailView detail, StageId stage, int version)
    {
        var id = detail.Offer.Id;
        IsDetailBusy = true;
        DetailMessage = null;
        try
        {
            var local = await sync.ChangeStageLocallyAsync(id, stage, CancellationToken.None);
            if (IsCurrent(version))
            {
                ShowDetail(local);
            }

            await ShowLocalAsync(CancellationToken.None);
            var result = await sync.SyncAsync(CancellationToken.None);
            await ShowLocalAsync(CancellationToken.None);
            ShowResult(result, userAsked: true);
            if (await store.GetOfferAsync(id, CancellationToken.None) is not { } current)
            {
                return;
            }

            if (IsCurrent(version))
            {
                // A refused change was dropped and the offer shows the server's stage again.
                var refused = result.Problems.Any(p => p.OfferId == id && p.Kind == SyncProblemKind.Refused);
                var message = _waiting.Contains(id) ? "offers.stageWaiting" : "offers.stageChanged";
                ShowDetail(current);
                ShowMessage(version, refused ? "offers.stageRefused" : message);
                await ShowHistoryAsync();
            }
        }
        catch (OfferNotFoundException)
        {
            await OfferDeletedAsync(id);
        }
        catch (ApiRejectedException)
        {
            // The change is saved here; the server refused the sync that followed it.
            ShowProblem(Texts.Get("offers.refused"));
        }
        catch (SessionExpiredException)
        {
            await EndSessionAsync(CancellationToken.None);
        }
        finally
        {
            if (IsCurrent(version))
            {
                IsDetailBusy = false;
            }
        }
    }

    /// <summary>The offer was deleted on another device: it leaves the list, which says why (its panel closes).</summary>
    private async Task OfferDeletedAsync(Guid id)
    {
        await store.RemoveAsync(id, CancellationToken.None);
        await ShowLocalAsync(CancellationToken.None);
        ShowProblem(Texts.Get("offers.deleted"));
    }

    /// <summary>A message for the details panel, only while it still shows the offer it is about.</summary>
    private void ShowMessage(int version, string key, bool keep = false)
    {
        if (IsCurrent(version) && (!keep || DetailMessage is null))
        {
            DetailMessage = Texts.Get(key);
        }
    }

    private void ShowDetail(OfferDetail detail)
    {
        var offer = detail.Summary;
        Detail = new OfferDetailView(
            detail,
            OfferFormat.WorkMode(offer.WorkMode),
            OfferFormat.Salary(offer),
            OfferFormat.Date(offer.AppliedAt ?? offer.CreatedAt),
            detail.ExpiresAt is { } expires ? OfferFormat.Date(expires) : null);
        _settingStage = true;
        try
        {
            DetailStage = Stages.FirstOrDefault(s => s.Value == offer.Stage);
        }
        finally
        {
            _settingStage = false;
        }
    }

    /// <summary>Forgets what is shown (another account, or the session ended).</summary>
    private void Clear()
    {
        _all = [];
        Offers.Clear();
        Selected = null;
        Search = string.Empty;
        ForgetNewReminders();
        CountText = string.Empty;
        Folders = [];
        OfferFolderPath = null;
        _problems = null;
        Status = null;
    }

    private async Task EndSessionAsync(CancellationToken cancellationToken)
    {
        Clear();
        _shownFor = null;
        _pendingSelection = null;
        await auth.SignOutAsync(cancellationToken);
        await navigator.ShowSignInAsync();
    }
}
