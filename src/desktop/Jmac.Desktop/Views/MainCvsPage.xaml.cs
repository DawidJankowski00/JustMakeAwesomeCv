using Jmac.Desktop.Core.ViewModels;

namespace Jmac.Desktop.Views;

public partial class MainCvsPage : ContentPage
{
    private readonly MainCvsViewModel _model;

    public MainCvsPage(MainCvsViewModel model)
    {
        InitializeComponent();
        BindingContext = _model = model;
    }

    protected override void OnAppearing()
    {
        base.OnAppearing();
        if (_model.LoadCommand.CanExecute(null))
        {
            _model.LoadCommand.Execute(null);
        }
    }
}
