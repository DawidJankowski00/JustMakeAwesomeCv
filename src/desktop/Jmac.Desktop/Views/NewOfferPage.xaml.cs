using Jmac.Desktop.Core.ViewModels;

namespace Jmac.Desktop.Views;

public partial class NewOfferPage : ContentPage
{
    private readonly NewOfferViewModel _model;

    public NewOfferPage(NewOfferViewModel model)
    {
        InitializeComponent();
        model.Reset();
        BindingContext = _model = model;
        model.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(NewOfferViewModel.Error) && !string.IsNullOrEmpty(model.Error))
            {
                SemanticScreenReader.Announce(model.Error);
            }
        };
    }

    /// <summary>The link first: pasting it is the usual way to start (Ctrl+V right after Ctrl+N).</summary>
    protected override void OnAppearing()
    {
        base.OnAppearing();
        UrlEntry.Focus();
        if (_model.LoadCvsCommand.CanExecute(null))
        {
            _model.LoadCvsCommand.Execute(null);
        }
    }

    protected override void OnDisappearing()
    {
        base.OnDisappearing();
        _model.Dispose();
    }
}
