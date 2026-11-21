using Jmac.Desktop.Core.ViewModels;

namespace Jmac.Desktop.Views;

public partial class StartPage : ContentPage
{
    private readonly StartViewModel _model;

    public StartPage(StartViewModel model)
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
