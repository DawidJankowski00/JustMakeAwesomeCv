using Jmac.Desktop.Core.ViewModels;

namespace Jmac.Desktop.Views;

public partial class MySkillsPage : ContentPage
{
    private readonly MySkillsViewModel _model;

    public MySkillsPage(MySkillsViewModel model)
    {
        InitializeComponent();
        BindingContext = _model = model;
        model.PropertyChanged += (_, e) =>
        {
            // What was saved, refused or changed elsewhere is said aloud: it appears away from the pressed button.
            var said = e.PropertyName switch
            {
                nameof(MySkillsViewModel.Status) => model.Status,
                nameof(MySkillsViewModel.Conflict) => model.Conflict,
                _ => null,
            };
            if (!string.IsNullOrEmpty(said))
            {
                SemanticScreenReader.Announce(said);
            }
        };
    }

    /// <summary>Reads the library again (it may have changed in the web app); unsaved changes stay.</summary>
    protected override void OnAppearing()
    {
        base.OnAppearing();
        if (_model.LoadCommand.CanExecute(null))
        {
            _model.LoadCommand.Execute(null);
        }
    }
}
