using Jmac.Desktop.Core.ViewModels;

namespace Jmac.Desktop.Views;

public partial class ImportPage : ContentPage
{
    public ImportPage(ImportViewModel model)
    {
        InitializeComponent();
        BindingContext = model;
    }
}
