using Jmac.Desktop.Core.ViewModels;

namespace Jmac.Desktop.Views;

public partial class OffersPage : ContentPage
{
    private readonly OffersViewModel _model;

    public OffersPage(OffersViewModel model)
    {
        InitializeComponent();
        BindingContext = _model = model;
#if WINDOWS
        OfferList.HandlerChanged += (_, _) => NameRowsForScreenReaders();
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

#if WINDOWS
    /// <summary>
    /// On Windows a list row is announced by the name of MAUI's internal item wrapper; each row gets the
    /// offer's title, company, location, stage and date instead.
    /// </summary>
    private void NameRowsForScreenReaders()
    {
        if (OfferList.Handler?.PlatformView is Microsoft.UI.Xaml.Controls.ListViewBase list)
        {
            list.ContainerContentChanging += (_, args) =>
            {
                if (args.Item is Microsoft.Maui.Controls.Platform.ItemTemplateContext { Item: OfferRow row })
                {
                    Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(args.ItemContainer, row.AccessibleName);
                }
            };
        }
    }
#endif
}
