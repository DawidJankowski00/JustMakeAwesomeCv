using System.Net.Mail;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Jmac.Desktop.Core.Accounts;
using Jmac.Desktop.Core.Platform;
using Jmac.Desktop.Core.Resources;

namespace Jmac.Desktop.Core.ViewModels;

/// <summary>The sign-in page: Microsoft (deployed API) or the local API's development sign-in.</summary>
public sealed partial class SignInViewModel(IAuthService auth, INavigator navigator, LocalAccountData accountData) : ObservableObject
{
    [ObservableProperty]
    public partial string Email { get; set; } = string.Empty;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(SignInWithMicrosoftCommand), nameof(SignInForDevelopmentCommand))]
    public partial bool IsBusy { get; set; }

    [ObservableProperty]
    public partial string? Error { get; set; }

    public bool CanUseMicrosoft => auth.Methods.Microsoft;

    public bool CanUseDevelopment => auth.Methods.Development;

    public bool HasNoMethod => !CanUseMicrosoft && !CanUseDevelopment;

    [RelayCommand(CanExecute = nameof(CanSignIn))]
    private Task SignInWithMicrosoftAsync(CancellationToken cancellationToken) =>
        SignInAsync(() => auth.SignInWithMicrosoftAsync(cancellationToken));

    [RelayCommand(CanExecute = nameof(CanSignIn))]
    private Task SignInForDevelopmentAsync(CancellationToken cancellationToken)
    {
        var email = Email.Trim();
        if (!IsEmail(email))
        {
            Error = Texts.Get("error.email");
            return Task.CompletedTask;
        }

        return SignInAsync(() => auth.SignInForDevelopmentAsync(email, cancellationToken));
    }

    private bool CanSignIn() => !IsBusy;

    private async Task SignInAsync(Func<Task<Account>> signIn)
    {
        Error = null;
        IsBusy = true;
        try
        {
            var account = await signIn();
            await accountData.UseAsync(account, CancellationToken.None);
            await navigator.ShowMainAsync();
        }
        catch (SignInException failed) when (failed.Failure == SignInFailure.Cancelled)
        {
            // The user closed the browser: nothing to report.
        }
        catch (SignInException failed)
        {
            Error = Texts.Get(failed.Failure == SignInFailure.Unavailable ? "error.unavailable" : "error.rejected");
        }
        finally
        {
            IsBusy = false;
        }
    }

    private static bool IsEmail(string value) =>
        value.Length <= 254 && MailAddress.TryCreate(value, out var address) && address.Address == value;
}
