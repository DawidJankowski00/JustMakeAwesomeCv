using Jmac.Desktop.Core.ViewModels;

namespace Jmac.Desktop.Views;

public partial class ImportPage : ContentPage
{
    private readonly ImportViewModel _model;

    public ImportPage(ImportViewModel model)
    {
        InitializeComponent();
        BindingContext = _model = model;
    }

    /// <summary>A preview made for another account is forgotten.</summary>
    protected override void OnAppearing()
    {
        base.OnAppearing();
        _model.LoadCommand.Execute(null);
    }
}
