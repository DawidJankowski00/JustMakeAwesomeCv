using Jmac.Desktop.Core.Platform;
using Jmac.Desktop.Core.Resources;
using Microsoft.Maui.Networking;
using AppTheme = Jmac.Desktop.Core.Settings.AppTheme;

namespace Jmac.Desktop.Platform;

/// <summary>Moves between the sign-in page and the app through the shell's absolute routes.</summary>
internal sealed class ShellNavigator : INavigator
{
    public Task ShowSignInAsync() => MainThread.InvokeOnMainThreadAsync(() => Shell.Current.GoToAsync("//signin"));

    public Task ShowMainAsync() => MainThread.InvokeOnMainThreadAsync(() => Shell.Current.GoToAsync("//start"));
}

internal sealed class MauiNetworkStatus : INetworkStatus
{
    public bool IsOnline => Connectivity.Current.NetworkAccess == NetworkAccess.Internet;
}

internal sealed class MauiThemeApplier : IThemeApplier
{
    public void Apply(AppTheme theme)
    {
        if (Application.Current is { } app)
        {
            app.UserAppTheme = ToMaui(theme);
        }
    }

    public static Microsoft.Maui.ApplicationModel.AppTheme ToMaui(AppTheme theme) => theme switch
    {
        AppTheme.Light => Microsoft.Maui.ApplicationModel.AppTheme.Light,
        AppTheme.Dark => Microsoft.Maui.ApplicationModel.AppTheme.Dark,
        _ => Microsoft.Maui.ApplicationModel.AppTheme.Unspecified,
    };
}

/// <summary>An interface text in the current language: <c>Text="{l:Text signIn.title}"</c>.</summary>
[ContentProperty(nameof(Key))]
[AcceptEmptyServiceProvider]
public sealed class TextExtension : IMarkupExtension<string>
{
    public string Key { get; set; } = string.Empty;

    public string ProvideValue(IServiceProvider serviceProvider) => Texts.Get(Key);

    object IMarkupExtension.ProvideValue(IServiceProvider serviceProvider) => ProvideValue(serviceProvider);
}
