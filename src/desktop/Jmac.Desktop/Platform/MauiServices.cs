using Jmac.Desktop.Core.Platform;
using Jmac.Desktop.Core.Resources;
using Jmac.Desktop.Core.ViewModels;
using Microsoft.Maui.Networking;
using AppTheme = Jmac.Desktop.Core.Settings.AppTheme;

namespace Jmac.Desktop.Platform;

/// <summary>Moves between the app's areas through the shell's routes.</summary>
internal sealed class ShellNavigator(IServiceProvider services) : INavigator
{
    public const string NewOfferRoute = "newoffer";

    public Task ShowSignInAsync() => GoToAsync("//signin");

    public Task ShowMainAsync() => GoToAsync("//offers");

    public Task ShowNewOfferAsync() => GoToAsync(NewOfferRoute);

    public Task ShowOffersAsync(Guid? selected = null)
    {
        if (selected is { } id)
        {
            services.GetRequiredService<OffersViewModel>().SelectWhenShown(id);
        }

        return GoToAsync("//offers");
    }

    private static Task GoToAsync(string route) => MainThread.InvokeOnMainThreadAsync(() => Shell.Current.GoToAsync(route));
}

internal sealed class MauiNetworkStatus : INetworkStatus
{
    public bool IsOnline => Connectivity.Current.NetworkAccess == NetworkAccess.Internet;
}

/// <summary>Links open in the system browser; text goes to the system clipboard.</summary>
internal sealed class MauiDesktopShell : IDesktopShell
{
    public Task OpenAsync(Uri url) => Launcher.Default.OpenAsync(url);

    public Task OpenPathAsync(string path) => Directory.Exists(path)
        ? Launcher.Default.OpenAsync(new Uri(path))
        : Launcher.Default.OpenAsync(new OpenFileRequest(Path.GetFileName(path), new ReadOnlyFile(path)));

    public Task CopyAsync(string text) => Clipboard.Default.SetTextAsync(text);
}

/// <summary>Deleted offer files go to the recycle bin (Windows) or the Trash (macOS), never deleted for good.</summary>
internal sealed class SystemRecycleBin : Jmac.Desktop.Core.Files.IRecycleBin
{
    public void RecycleFile(string path)
    {
#if WINDOWS
        Microsoft.VisualBasic.FileIO.FileSystem.DeleteFile(path, Microsoft.VisualBasic.FileIO.UIOption.OnlyErrorDialogs, Microsoft.VisualBasic.FileIO.RecycleOption.SendToRecycleBin);
#else
        Trash(path);
#endif
    }

    public void RecycleDirectory(string path)
    {
#if WINDOWS
        Microsoft.VisualBasic.FileIO.FileSystem.DeleteDirectory(path, Microsoft.VisualBasic.FileIO.UIOption.OnlyErrorDialogs, Microsoft.VisualBasic.FileIO.RecycleOption.SendToRecycleBin);
#else
        Trash(path);
#endif
    }

#if !WINDOWS
    private static void Trash(string path)
    {
        if (!Foundation.NSFileManager.DefaultManager.TrashItem(Foundation.NSUrl.FromFilename(path), out _, out var error))
        {
            throw new IOException($"{path} could not be moved to the Trash: {error?.LocalizedDescription}");
        }
    }
#endif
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
