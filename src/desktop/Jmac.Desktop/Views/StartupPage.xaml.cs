using Jmac.Desktop.Core.ViewModels;

namespace Jmac.Desktop.Views;

public partial class StartupPage : ContentPage
{
    private readonly StartupViewModel _model;
    private bool _started;

    public StartupPage(StartupViewModel model)
    {
        InitializeComponent();
        BindingContext = _model = model;
        model.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(StartupViewModel.Error) && !string.IsNullOrEmpty(model.Error))
            {
                SemanticScreenReader.Announce(model.Error);
            }
        };
    }

    /// <summary>Starts once, when the window first shows the page (the API needs a few seconds; the page shows that).</summary>
    protected override void OnAppearing()
    {
        base.OnAppearing();
        if (!_started && _model.StartCommand.CanExecute(null))
        {
            _started = true;
            _model.StartCommand.Execute(null);
        }
    }
}
