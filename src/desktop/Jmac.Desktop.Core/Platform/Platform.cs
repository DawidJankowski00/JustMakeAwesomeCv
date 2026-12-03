using Jmac.Desktop.Core.Settings;

namespace Jmac.Desktop.Core.Platform;

/// <summary>Moves between the main areas of the app (implemented by the MAUI shell).</summary>
public interface INavigator
{
    Task ShowSignInAsync();

    /// <summary>The local edition's first-run page (name, e-mail, language).</summary>
    Task ShowFirstRunAsync();

    Task ShowMainAsync();

    Task ShowNewOfferAsync();

    /// <summary>Back to the offer list, with the offer selected (when given).</summary>
    Task ShowOffersAsync(Guid? selected = null);

    /// <summary>Opens one of the app's pages (the command palette).</summary>
    Task ShowAsync(AppPage page);
}

/// <summary>Pages of the side menu.</summary>
public enum AppPage
{
    Offers,
    MySkills,
    MainCvs,
    Import,
    Start,
    Settings,
}

/// <summary>Whether this computer has a network connection.</summary>
public interface INetworkStatus
{
    bool IsOnline { get; }
}

/// <summary>Opens links in the browser and copies text (platform services).</summary>
public interface IDesktopShell
{
    Task OpenAsync(Uri url);

    /// <summary>Opens a file with its app, or a folder in Explorer / Finder.</summary>
    Task OpenPathAsync(string path);

    Task CopyAsync(string text);
}

/// <summary>Applies the theme to the running app.</summary>
public interface IThemeApplier
{
    void Apply(AppTheme theme);
}

/// <summary>Lets the user choose a file (platform dialog).</summary>
public interface IFileChooser
{
    /// <summary>The chosen PDF's path, or null when the user cancelled.</summary>
    Task<string?> ChoosePdfAsync();
}
