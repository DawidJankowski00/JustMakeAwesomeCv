using Jmac.Desktop.Core.ViewModels;

namespace Jmac.Desktop.Views;

public partial class SettingsPage : ContentPage
{
    private readonly SettingsViewModel _model;

    public SettingsPage(SettingsViewModel model)
    {
        InitializeComponent();
        BindingContext = _model = model;
    }

    protected override void OnAppearing()
    {
        base.OnAppearing();
        _model.LoadCommand.Execute(null);
    }

    protected override void OnDisappearing()
    {
        base.OnDisappearing();
        _model.Dispose();
    }
}
