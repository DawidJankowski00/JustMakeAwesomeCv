using Jmac.Desktop.Core.ViewModels;

namespace Jmac.Desktop.Views;

public partial class SettingsPage : ContentPage
{
    private readonly SettingsViewModel _model;
    private readonly PartVersionsViewModel _parts;

    public SettingsPage(SettingsViewModel model, PartVersionsViewModel parts)
    {
        InitializeComponent();
        BindingContext = _model = model;
        PartVersions.BindingContext = _parts = parts;
    }

    protected override void OnAppearing()
    {
        base.OnAppearing();
        _model.LoadCommand.Execute(null);
        _parts.LoadCommand.Execute(null);
    }

    protected override void OnDisappearing()
    {
        base.OnDisappearing();
        _model.Dispose();
    }
}
