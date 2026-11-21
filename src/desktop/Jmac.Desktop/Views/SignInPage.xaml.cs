using Jmac.Desktop.Core.ViewModels;

namespace Jmac.Desktop.Views;

public partial class SignInPage : ContentPage
{
    public SignInPage(SignInViewModel model)
    {
        InitializeComponent();
        BindingContext = model;
        model.PropertyChanged += (_, e) =>
        {
            // Errors are announced, so screen reader users hear why the sign-in failed.
            if (e.PropertyName == nameof(SignInViewModel.Error) && !string.IsNullOrEmpty(model.Error))
            {
                SemanticScreenReader.Announce(model.Error);
            }
        };
    }
}
