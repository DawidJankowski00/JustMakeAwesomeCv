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

    public Task ShowFirstRunAsync() => GoToAsync("//firstrun");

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

    public Task ShowAsync(AppPage page) => GoToAsync(page switch
    {
        AppPage.MySkills => "//myskills",
        AppPage.MainCvs => "//maincvs",
        AppPage.Import => "//import",
        AppPage.Start => "//start",
        AppPage.Settings => "//settings",
        _ => "//offers",
    });

    private static Task GoToAsync(string route) => MainThread.InvokeOnMainThreadAsync(() => Shell.Current.GoToAsync(route));
}

/// <summary>The app's window: hidden in the tray or minimized.</summary>
internal sealed class MauiAppWindow : Jmac.Desktop.Core.Updates.IAppWindow
{
#if WINDOWS
    public bool IsHidden =>
        (Application.Current?.Windows is { Count: > 0 } windows ? windows[0] : null)?.Handler?.PlatformView is Microsoft.UI.Xaml.Window window
        && (!window.AppWindow.IsVisible
            || window.AppWindow.Presenter is Microsoft.UI.Windowing.OverlappedPresenter { State: Microsoft.UI.Windowing.OverlappedPresenterState.Minimized });
#else
    public bool IsHidden => false;
#endif
}

internal sealed class MauiNetworkStatus : INetworkStatus
{
    public bool IsOnline => Connectivity.Current.NetworkAccess == NetworkAccess.Internet;
}

/// <summary>Links open in the system browser; text goes to the system clipboard.</summary>
internal sealed class MauiDesktopShell : IDesktopShell
{
    public Task OpenAsync(Uri url) => Launcher.Default.OpenAsync(url);

    /// <summary>A file with its app, a folder in Explorer / Finder (paths with "#" or spaces included).</summary>
    public Task OpenPathAsync(string path)
    {
#if WINDOWS
        using var process = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(path) { UseShellExecute = true });
        return Task.CompletedTask;
#else
        return Directory.Exists(path)
            ? Launcher.Default.OpenAsync(new Uri(Foundation.NSUrl.CreateFileUrl(path, true, null).AbsoluteString!))
            : Launcher.Default.OpenAsync(new OpenFileRequest(Path.GetFileName(path), new ReadOnlyFile(path)));
#endif
    }

    public Task CopyAsync(string text) => Clipboard.Default.SetTextAsync(text);
}

/// <summary>The system dialog for choosing a PDF.</summary>
internal sealed class MauiFileChooser : IFileChooser
{
    private static readonly FilePickerFileType Pdf = new(new Dictionary<DevicePlatform, IEnumerable<string>>
    {
        [DevicePlatform.WinUI] = [".pdf"],
        [DevicePlatform.MacCatalyst] = ["com.adobe.pdf"],
    });

    public Task<string?> ChoosePdfAsync() =>
        MainThread.InvokeOnMainThreadAsync(async () =>
            (await FilePicker.Default.PickAsync(new PickOptions { FileTypes = Pdf }))?.FullPath);
}

/// <summary>Shows a modal confirmation dialog on the active MAUI window.</summary>
internal sealed class MauiUserConfirmation : Jmac.Desktop.Core.Local.IUserConfirmation
{
    public Task<bool> ConfirmAsync(string title, string message, string accept, string cancel) =>
        MainThread.InvokeOnMainThreadAsync(async () =>
        {
            var page = Application.Current?.Windows is { Count: > 0 } windows ? windows[0].Page : null;
            return page is not null && await page.DisplayAlertAsync(title, message, accept, cancel);
        });
}

/// <summary>
/// Deleted offer files go to the recycle bin (Windows) or the Trash (macOS), never deleted for good. It runs during
/// the sync in the background: no dialog is ever shown; a failure (a file in use) is an IOException and the sync
/// tries again next time.
/// </summary>
internal sealed partial class SystemRecycleBin : Jmac.Desktop.Core.Files.IRecycleBin
{
    public void RecycleFile(string path) => Recycle(path, isDirectory: false);

    public void RecycleDirectory(string path) => Recycle(path, isDirectory: true);

#if WINDOWS
    private const uint DeleteOperation = 0x0003;
    private const ushort AllowUndo = 0x0040, NoConfirmation = 0x0010, NoErrorUi = 0x0400, Silent = 0x0004;

    [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential, CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
    private struct FileOperation
    {
        public nint Window;
        public uint Function;
        public string From;
        public string? To;
        public ushort Flags;
        public int AnyAborted;
        public nint NameMappings;
        public string? ProgressTitle;
    }

    [System.Runtime.InteropServices.DllImport("shell32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
#pragma warning disable SYSLIB1054 // The struct holds strings: the runtime marshalling of DllImport is what it needs.
    private static extern int SHFileOperationW(ref FileOperation operation);
#pragma warning restore SYSLIB1054

#pragma warning disable IDE0060, S1172 // The shell removes files and folders the same way; macOS needs to know.
    private static void Recycle(string path, bool isDirectory)
#pragma warning restore IDE0060, S1172
    {
        // The shell removes files and folders alike; the list of paths ends with an empty one (two NULs, one added by marshalling).
        var operation = new FileOperation
        {
            Function = DeleteOperation,
            From = Path.GetFullPath(path) + "\0",
            Flags = (ushort)(AllowUndo | NoConfirmation | NoErrorUi | Silent),
        };
        var result = SHFileOperationW(ref operation);
        if (result != 0 || operation.AnyAborted != 0)
        {
            throw new IOException($"{path} could not be moved to the recycle bin (error {result}).");
        }
    }
#else
    private static void Recycle(string path, bool isDirectory)
    {
        if (!Foundation.NSFileManager.DefaultManager.TrashItem(Foundation.NSUrl.CreateFileUrl(path, isDirectory, null), out _, out var error))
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
