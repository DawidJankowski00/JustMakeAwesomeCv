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
/// refresh, the board, everything in the selected offer's tabs, the offer to another stage). Enter runs the first entry.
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
            entries.AddRange(OfferActions(selected).Where(item => term.Length > 0 && Matches(item.Title)));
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
        if (offers.HasFilters)
        {
            yield return new PaletteItem(Texts.Get("offers.clearFilters"), null, () =>
            {
                offers.ClearFiltersCommand.Execute(null);
                return navigator.ShowOffersAsync();
            });
        }

        yield return new PaletteItem(Texts.Get("nav.mySkills"), null, () => navigator.ShowAsync(AppPage.MySkills));
        yield return new PaletteItem(Texts.Get("nav.mainCvs"), null, () => navigator.ShowAsync(AppPage.MainCvs));
        yield return new PaletteItem(Texts.Get("nav.import"), null, () => navigator.ShowAsync(AppPage.Import));
        yield return new PaletteItem(Texts.Get("nav.settings"), null, () => navigator.ShowAsync(AppPage.Settings));
    }

    /// <summary>What the tabs of the selected offer hold: each entry opens the tab first, so its result is in view.</summary>
    private IEnumerable<PaletteItem> OfferActions(OfferRow selected)
    {
        PaletteItem Item(string title, OfferTab? tab, Func<Task> run) => new(title, $"{selected.Title} · {selected.Company}", async () =>
        {
            if (tab is { } shown)
            {
                offers.Tab = shown;
            }

            await navigator.ShowOffersAsync(selected.Offer.Id);
            await run();
        });

        foreach (var tab in Enum.GetValues<OfferTab>())
        {
            yield return Item(Texts.Format("palette.tab", Texts.Get($"offers.tab.{tab}")), tab, () => Task.CompletedTask);
        }

        yield return Item(Texts.Get("reminders.title"), null, () =>
        {
            offers.IsRemindersOpen = true;
            return Task.CompletedTask;
        });
        if (offers.Detail is { HasLink: true })
        {
            yield return Item(Texts.Get("offers.openLink"), null, () => offers.OpenLinkCommand.ExecuteAsync(null));
            yield return Item(Texts.Get("offers.copyLink"), null, () => offers.CopyLinkCommand.ExecuteAsync(null));
        }

        yield return Item(Texts.Get("match.check"), OfferTab.Cv, () => offers.CheckMatchCommand.ExecuteAsync(null));
        yield return Item(Texts.Get("match.tailor"), OfferTab.Cv, () => offers.OpenTailorCommand.ExecuteAsync(null));
        if (offers.Draft is not null)
        {
            yield return Item(Texts.Get("drafts.review"), OfferTab.Cv, () => offers.ReviewDraftCommand.ExecuteAsync(null));
        }

        if (offers.HasCvFolder)
        {
            // The button adds the CV in the offer's language; the other one is here.
            yield return Item(OffersViewModel.MainCvText("pl"), OfferTab.Cv, () => offers.AddMainCvCommand.ExecuteAsync("pl"));
            yield return Item(OffersViewModel.MainCvText("en"), OfferTab.Cv, () => offers.AddMainCvCommand.ExecuteAsync("en"));
        }

        if (offers.OfferFolderPath is not null)
        {
            yield return Item(Texts.Get("files.openFolder"), OfferTab.Files, () => offers.OpenOfferFolderCommand.ExecuteAsync(null));
        }
    }
}
