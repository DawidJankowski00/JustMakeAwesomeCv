using Jmac.Desktop.Core.ViewModels;

namespace Jmac.Desktop.Views;

public partial class FirstRunPage : ContentPage
{
    private readonly FirstRunViewModel _model;

    public FirstRunPage(FirstRunViewModel model)
    {
        InitializeComponent();
        BindingContext = _model = model;
        model.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(FirstRunViewModel.Error) && !string.IsNullOrEmpty(model.Error))
            {
                SemanticScreenReader.Announce(model.Error);
            }
        };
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
