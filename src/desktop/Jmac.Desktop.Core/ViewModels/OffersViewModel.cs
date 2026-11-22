using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Jmac.Desktop.Core.Accounts;
using Jmac.Desktop.Core.Offers;
using Jmac.Desktop.Core.Platform;
using Jmac.Desktop.Core.Resources;
using Jmac.Desktop.Core.Users;

namespace Jmac.Desktop.Core.ViewModels;

public enum OfferSort
{
    Applied,
    Title,
    Company,
    Stage,
    Updated,
}

/// <summary>One row of the offer list.</summary>
public sealed record OfferRow(OfferSummary Offer, string StageLabel, string StageColor, string Applied, string? Salary)
{
    public string Title => Offer.Title;

    public string Company => Offer.Company;

    public string? Location => Offer.Location;

    /// <summary>What a screen reader says for the row.</summary>
    public string AccessibleName => string.Join(", ", new[] { Title, Company, Location, StageLabel, Applied }.Where(part => !string.IsNullOrEmpty(part)));
}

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
}

/// <summary>
/// The offer list: the local copy (works offline), refreshed from the API when online; search, filters and
/// sorting run in memory (instant for thousands of offers, and case-insensitive with Polish letters). The
/// details panel reads the latest version from the API and changes the stage there.
/// </summary>
public sealed partial class OffersViewModel(
    IOfferStore store,
    OfferRefresher refresher,
    IOfferClient client,
    INetworkStatus network,
    INavigator navigator,
    IAuthService auth,
    IDesktopShell shell) : ObservableObject
{
    private IReadOnlyList<OfferSummary> _all = [];
    private Dictionary<StageId, Stage> _stages = [];
    private bool _settingStage;
    private bool _keepDetail;
    private Guid? _pendingSelection;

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
    public partial Choice<StageId?>? StageFilter { get; set; }

    [ObservableProperty]
    public partial Choice<WorkMode?>? WorkModeFilter { get; set; }

    [ObservableProperty]
    public partial bool InProgressOnly { get; set; }

    [ObservableProperty]
    public partial OfferSort SortBy { get; set; } = OfferSort.Applied;

    [ObservableProperty]
    public partial bool SortDescending { get; set; } = true;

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
    [NotifyPropertyChangedFor(nameof(HasDetail))]
    public partial OfferDetailView? Detail { get; set; }

    [ObservableProperty]
    public partial Choice<StageId>? DetailStage { get; set; }

    [ObservableProperty]
    public partial bool IsDetailBusy { get; set; }

    [ObservableProperty]
    public partial string? DetailMessage { get; set; }

    public bool HasDetail => Detail is not null;

    /// <summary>The details load or stage change running in the background (tests wait for it).</summary>
    internal Task DetailTask { get; private set; } = Task.CompletedTask;

    /// <summary>Shows the local copy at once, then refreshes it from the API when online.</summary>
    [RelayCommand]
    private async Task LoadAsync(CancellationToken cancellationToken)
    {
        await ShowLocalAsync(cancellationToken);
        await RefreshAsync(cancellationToken);
    }

    [RelayCommand]
    private async Task RefreshAsync(CancellationToken cancellationToken)
    {
        if (!network.IsOnline)
        {
            Status = Texts.Get("offers.offline");
            return;
        }

        IsRefreshing = true;
        try
        {
            await refresher.RefreshAsync(cancellationToken);
            Status = null;
            await ShowLocalAsync(cancellationToken);
        }
        catch (ApiUnavailableException)
        {
            Status = Texts.Get("offers.unavailable");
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

    partial void OnSelectedChanged(OfferRow? value)
    {
        if (value is null)
        {
            Detail = null;
            return;
        }

        if (!_keepDetail)
        {
            DetailTask = LoadDetailAsync(value.Offer.Id);
        }
    }

    partial void OnDetailStageChanged(Choice<StageId>? value)
    {
        if (!_settingStage && value is not null && Detail is { } detail && value.Value != detail.Offer.Stage)
        {
            DetailTask = ChangeStageAsync(detail, value.Value);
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

        _all = await store.GetOffersAsync(cancellationToken);
        ApplyFilter();
    }

    private void ApplyFilter()
    {
        var compare = CultureInfo.CurrentCulture.CompareInfo;
        bool Contains(string? text, string term) =>
            text is not null && compare.IndexOf(text, term, CompareOptions.IgnoreCase | CompareOptions.IgnoreNonSpace) >= 0;

        var term = Search.Trim();
        var matches = _all.Where(o =>
            (term.Length == 0 || Contains(o.Title, term) || Contains(o.Company, term) || Contains(o.Location, term) || Contains(o.SourceUrl, term))
            && (StageFilter?.Value is not { } stage || o.Stage == stage)
            && (WorkModeFilter?.Value is not { } mode || o.WorkMode == mode)
            && (!InProgressOnly || (_stages.TryGetValue(o.Stage, out var s) && s.IsActivePipeline)));

        var rows = Order(matches).Select(ToRow).ToList();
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
        Selected = reselect;
        _keepDetail = false;
    }

    private IEnumerable<OfferSummary> Order(IEnumerable<OfferSummary> offers)
    {
        var culture = StringComparer.Create(CultureInfo.CurrentCulture, ignoreCase: true);
        IOrderedEnumerable<OfferSummary> ordered = SortBy switch
        {
            OfferSort.Title => offers.OrderBy(o => o.Title, culture),
            OfferSort.Company => offers.OrderBy(o => o.Company, culture),
            OfferSort.Stage => offers.OrderBy(o => _stages.TryGetValue(o.Stage, out var s) ? s.SortPriority : int.MaxValue),
            OfferSort.Updated => offers.OrderBy(o => o.UpdatedAt),
            _ => offers.OrderBy(o => o.AppliedAt ?? o.CreatedAt),
        };
        return SortDescending ? ordered.Reverse() : ordered;
    }

    private OfferRow ToRow(OfferSummary offer)
    {
        var stage = _stages.GetValueOrDefault(offer.Stage);
        return new OfferRow(
            offer,
            stage?.Label(CultureInfo.CurrentUICulture) ?? offer.Stage.ToString(),
            stage?.Color ?? "#64748B",
            OfferFormat.Date(offer.AppliedAt ?? offer.CreatedAt),
            OfferFormat.Salary(offer));
    }

    private async Task LoadDetailAsync(Guid id)
    {
        DetailMessage = null;
        if (await store.GetOfferAsync(id, CancellationToken.None) is { } local)
        {
            ShowDetail(local);
        }

        if (!network.IsOnline)
        {
            return;
        }

        IsDetailBusy = true;
        try
        {
            var fresh = await client.GetOfferAsync(id, CancellationToken.None);
            await store.SaveAsync(fresh, CancellationToken.None);
            if (Selected?.Offer.Id == id)
            {
                ShowDetail(fresh);
            }
        }
        catch (OfferNotFoundException)
        {
            await store.RemoveAsync(id, CancellationToken.None);
            DetailMessage = Texts.Get("offers.deleted");
            await ShowLocalAsync(CancellationToken.None);
        }
        catch (ApiUnavailableException)
        {
            DetailMessage = Texts.Get("offers.detailOffline");
        }
        catch (SessionExpiredException)
        {
            await EndSessionAsync(CancellationToken.None);
        }
        finally
        {
            IsDetailBusy = false;
        }
    }

    private async Task ChangeStageAsync(OfferDetailView detail, StageId stage)
    {
        if (!network.IsOnline || detail.Detail.ETag is null)
        {
            DetailMessage = Texts.Get("offers.stageNeedsServer");
            ShowDetail(detail.Detail);
            return;
        }

        IsDetailBusy = true;
        DetailMessage = null;
        try
        {
            var updated = await client.ChangeStageAsync(detail.Offer.Id, stage, detail.Detail.ETag, CancellationToken.None);
            await store.SaveAsync(updated, CancellationToken.None);
            ShowDetail(updated);
            DetailMessage = Texts.Get("offers.stageChanged");
            _all = await store.GetOffersAsync(CancellationToken.None);
            ApplyFilter();
        }
        catch (OfferChangedException)
        {
            await LoadDetailAsync(detail.Offer.Id);
            DetailMessage ??= Texts.Get("offers.changedElsewhere");
        }
        catch (OfferNotFoundException)
        {
            await store.RemoveAsync(detail.Offer.Id, CancellationToken.None);
            DetailMessage = Texts.Get("offers.deleted");
            await ShowLocalAsync(CancellationToken.None);
        }
        catch (ApiUnavailableException)
        {
            DetailMessage = Texts.Get("offers.stageNeedsServer");
            ShowDetail(detail.Detail);
        }
        catch (SessionExpiredException)
        {
            await EndSessionAsync(CancellationToken.None);
        }
        finally
        {
            IsDetailBusy = false;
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
        DetailStage = Stages.FirstOrDefault(s => s.Value == offer.Stage);
        _settingStage = false;
    }

    private async Task EndSessionAsync(CancellationToken cancellationToken)
    {
        await auth.SignOutAsync(cancellationToken);
        await navigator.ShowSignInAsync();
    }
}
