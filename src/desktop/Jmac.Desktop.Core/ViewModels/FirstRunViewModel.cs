using System.Net.Mail;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Jmac.Desktop.Core.Platform;
using Jmac.Desktop.Core.Resources;
using Jmac.Desktop.Core.Settings;
using Jmac.Desktop.Core.Users;

namespace Jmac.Desktop.Core.ViewModels;

/// <summary>
/// The local edition's first start: the name and e-mail for the CVs and the language. Saved to the account
/// once; later starts skip the page.
/// </summary>
public sealed partial class FirstRunViewModel(IUserClient users, SettingsService settings, INavigator navigator) : ObservableObject
{
    public const int MaxNameLength = 200;

    [ObservableProperty]
    public partial string Name { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string Email { get; set; } = string.Empty;

    public IReadOnlyList<Choice<AppLanguage>> Languages { get; } =
    [
        new(AppLanguage.Polish, "Polski"),
        new(AppLanguage.English, "English"),
    ];

    [ObservableProperty]
    public partial Choice<AppLanguage>? Language { get; set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(SaveCommand))]
    public partial bool IsBusy { get; set; }

    [ObservableProperty]
    public partial string? Error { get; set; }

    /// <summary>Fills in what the API already knows (the OS user name) and the language of the interface.</summary>
    [RelayCommand]
    private async Task LoadAsync(CancellationToken cancellationToken)
    {
        Language ??= Languages[System.Globalization.CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "pl" ? 0 : 1];
        try
        {
            var user = await users.GetCurrentUserAsync(cancellationToken);
            if (Name.Length == 0)
            {
                Name = user.DisplayName ?? string.Empty;
            }

            if (Email.Length == 0)
            {
                Email = user.Email ?? string.Empty;
            }
        }
        catch (Exception failure) when (failure is ApiUnavailableException or ApiRejectedException or SessionExpiredException)
        {
            // The fields stay empty; saving reports the problem.
        }
    }

    [RelayCommand(CanExecute = nameof(CanSave))]
    private async Task SaveAsync(CancellationToken cancellationToken)
    {
        var name = Name.Trim();
        var email = Email.Trim();
        if (name.Length is 0 or > MaxNameLength)
        {
            Error = Texts.Format("firstRun.nameRequired", MaxNameLength);
            return;
        }

        if (email.Length > 0 && !IsEmail(email))
        {
            Error = Texts.Get("error.email");
            return;
        }

        var language = Language?.Value ?? AppLanguage.English;
        Error = null;
        IsBusy = true;
        try
        {
            await users.UpdateOwnerAsync(new OwnerProfile(name, email.Length > 0 ? email : null, language == AppLanguage.Polish ? "pl" : "en"), cancellationToken);
            var current = await settings.LoadAsync(cancellationToken);
            await settings.SaveAsync(current with { Language = language }, cancellationToken);
            await settings.MarkFirstRunDoneAsync(cancellationToken);
            await navigator.ShowMainAsync();
        }
        catch (Exception failure) when (failure is ApiUnavailableException or SessionExpiredException)
        {
            Error = Texts.Get("error.unavailable");
        }
        catch (ApiRejectedException)
        {
            Error = Texts.Get("error.rejected");
        }
        finally
        {
            IsBusy = false;
        }
    }

    private bool CanSave() => !IsBusy;

    private static bool IsEmail(string value) =>
        value.Length <= 254 && MailAddress.TryCreate(value, out var address) && address.Address == value;
}
