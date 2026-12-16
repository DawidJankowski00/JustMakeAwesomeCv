using Jmac.Desktop.Core.Updates;
using Jmac.Desktop.Core.ViewModels;

namespace Jmac.Desktop.Views;

public partial class OffersPage : ContentPage
{
    private readonly OffersViewModel _model;

    private readonly IServiceProvider _services;

    public OffersPage(OffersViewModel model, AppUpdater updater, IServiceProvider services)
    {
        InitializeComponent();
        _services = services;
        BindingContext = _model = model;
        UpdateBanner.BindingContext = updater;
#if WINDOWS
        OfferList.HandlerChanged += (_, _) => NameRowsForScreenReaders();
        OfferList.HandlerChanging += (_, e) =>
        {
            if (e.OldHandler?.PlatformView is Microsoft.UI.Xaml.Controls.ListViewBase old)
            {
                old.ContainerContentChanging -= NameRow;
            }
        };
#endif
    }

    /// <summary>Shows the local copy, then refreshes it from the server (also after adding an offer).</summary>
    protected override void OnAppearing()
    {
        base.OnAppearing();
        if (_model.LoadCommand.CanExecute(null))
        {
            _model.LoadCommand.Execute(null);
        }
    }

    private void OnFind(object? sender, EventArgs e) => SearchEntry.Focus();

    /// <summary>A tab starts at its top, wherever the previous one was scrolled to.</summary>
    private async void OnTabClicked(object? sender, EventArgs e) => await TabScroll.ScrollToAsync(0, 0, animated: false);

    /// <summary>The command palette (Ctrl+K / Cmd+K).</summary>
    private async void OnPalette(object? sender, EventArgs e) =>
        await Navigation.PushModalAsync(_services.GetRequiredService<CommandPalettePage>());

    private void OnCardDragStarting(object? sender, DragStartingEventArgs e)
    {
        if (sender is BindableObject { BindingContext: OfferRow card })
        {
            e.Data.Properties["card"] = card;
        }
    }

    /// <summary>A card dropped on a column moves the offer to that stage.</summary>
    private void OnCardDropped(object? sender, DropEventArgs e)
    {
        if (sender is BindableObject { BindingContext: BoardColumn column }
            && e.Data.Properties.TryGetValue("card", out var dragged) && dragged is OfferRow card
            && _model.MoveCommand.CanExecute(null))
        {
            _model.MoveCommand.Execute(new BoardMove(card, column.Stage));
        }
    }

    /// <summary>A folder kept only on this computer, or synced again (the row shows the saved state after the change).</summary>
    private void OnLocalOnlyChanged(object? sender, CheckedChangedEventArgs e)
    {
        if (sender is CheckBox { BindingContext: FolderRow folder } && e.Value != folder.LocalOnly
            && _model.ToggleLocalOnlyCommand.CanExecute(folder))
        {
            _model.ToggleLocalOnlyCommand.Execute(folder);
        }
    }

#if WINDOWS
    /// <summary>
    /// On Windows a list row is announced by the name of MAUI's internal item wrapper; each row gets the
    /// offer's title, company, location, stage and date instead.
    /// </summary>
    private void NameRowsForScreenReaders()
    {
        if (OfferList.Handler?.PlatformView is Microsoft.UI.Xaml.Controls.ListViewBase list)
        {
            // Once per list control: a new handler gets the handler of the old one removed first.
            list.ContainerContentChanging -= NameRow;
            list.ContainerContentChanging += NameRow;
        }
    }

    private static void NameRow(Microsoft.UI.Xaml.Controls.ListViewBase sender, Microsoft.UI.Xaml.Controls.ContainerContentChangingEventArgs args)
    {
        if (args.Item is Microsoft.Maui.Controls.Platform.ItemTemplateContext { Item: OfferRow row })
        {
            Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(args.ItemContainer, row.AccessibleName);
        }
    }
#endif
}
