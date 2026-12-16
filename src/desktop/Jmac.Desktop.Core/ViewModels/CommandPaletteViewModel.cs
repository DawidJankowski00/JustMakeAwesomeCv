using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Jmac.Desktop.Core.Offers;
using Jmac.Desktop.Core.Platform;
using Jmac.Desktop.Core.Resources;
using Jmac.SharedKernel.Text;

namespace Jmac.Desktop.Core.ViewModels;

/// <summary>An entry of the command palette: what it says and what it does.</summary>
public sealed record PaletteItem(string Title, string? Detail, Func<Task> Run)
{
    public string AccessibleName => Detail is null ? Title : $"{Title}, {Detail}";
}

/// <summary>
/// The command palette (Ctrl+K / Cmd+K): type to find an offer and jump to it, open a page, or run an action (a new offer,
/// refresh, the board, the selected offer to another stage). Enter runs the first entry.
/// </summary>
public sealed partial class CommandPaletteViewModel(OffersViewModel offers, INavigator navigator, SettingsLink? settings = null) : ObservableObject
{
    /// <summary>Entries shown at most (the rest is found by typing more).</summary>
    public const int MaxItems = 12;

    public ObservableCollection<PaletteItem> Items { get; } = [];

    [ObservableProperty]
    public partial string Query { get; set; } = string.Empty;

    /// <summary>Raised when an entry ran: the palette closes.</summary>
    public event EventHandler? Done;

    /// <summary>Fills the list for an empty query (the palette opens with it).</summary>
    public void Open()
    {
        Query = string.Empty;
        Refresh();
    }

    partial void OnQueryChanged(string value) => Refresh();

    [RelayCommand]
    private async Task RunAsync(PaletteItem? item)
    {
        if ((item ?? Items.FirstOrDefault()) is not { } chosen)
        {
            return;
        }

        Done?.Invoke(this, EventArgs.Empty);
        await chosen.Run();
    }

    /// <summary>The settings, straight on one section (the sections this app has not stay closed).</summary>
    private IEnumerable<PaletteItem> SettingsSections() => settings is null
        ? []
        : Enum.GetValues<SettingsSection>().Select(section => new PaletteItem(
            Texts.Format("palette.settings", Texts.Get($"settings.section.{section}")),
            null,
            () =>
            {
                settings.Ask(section);
                return navigator.ShowAsync(AppPage.Settings);
            }));

    private void Refresh()
    {
        var term = Query.Trim();
        bool Matches(string? text) => term.Length == 0 || SearchText.Contains(text, term);

        var entries = new List<PaletteItem>();
        entries.AddRange(Commands().Where(c => Matches(c.Title)));
        if (offers.Selected is { } selected)
        {
            entries.AddRange(offers.Stages
                .Where(stage => stage.Value != selected.Offer.Stage)
                .Select(stage => new PaletteItem(
                    Texts.Format("palette.moveTo", stage.Label),
                    $"{selected.Title} · {selected.Company}",
                    () => offers.MoveCommand.ExecuteAsync(new BoardMove(selected, stage.Value))))
                .Where(item => term.Length > 0 && Matches(item.Title)));
        }

        if (term.Length > 0)
        {
            entries.AddRange(SettingsSections().Where(item => Matches(item.Title)));
            entries.AddRange(offers.Offers
                .Where(row => Matches(row.Title) || Matches(row.Company))
                .Select(row => new PaletteItem(row.Title, $"{row.Company} · {row.StageLabel}", async () =>
                {
                    offers.SelectWhenShown(row.Offer.Id);
                    await navigator.ShowOffersAsync(row.Offer.Id);
                })));
        }

        Items.Clear();
        foreach (var entry in entries.Take(MaxItems))
        {
            Items.Add(entry);
        }
    }

    private IEnumerable<PaletteItem> Commands()
    {
        yield return new PaletteItem(Texts.Get("offers.new"), null, navigator.ShowNewOfferAsync);
        yield return new PaletteItem(Texts.Get("offers.refresh"), null, () => offers.RefreshCommand.ExecuteAsync(null));
        yield return new PaletteItem(Texts.Get(offers.IsBoard ? "palette.list" : "palette.board"), null, () =>
        {
            offers.IsBoard = !offers.IsBoard;
            return navigator.ShowOffersAsync();
        });
        yield return new PaletteItem(Texts.Get("followUps.show"), null, () =>
        {
            offers.FollowUpOnly = true;
            return navigator.ShowOffersAsync();
        });
        yield return new PaletteItem(Texts.Get("nav.mySkills"), null, () => navigator.ShowAsync(AppPage.MySkills));
        yield return new PaletteItem(Texts.Get("nav.mainCvs"), null, () => navigator.ShowAsync(AppPage.MainCvs));
        yield return new PaletteItem(Texts.Get("nav.import"), null, () => navigator.ShowAsync(AppPage.Import));
        yield return new PaletteItem(Texts.Get("nav.settings"), null, () => navigator.ShowAsync(AppPage.Settings));
    }
}
