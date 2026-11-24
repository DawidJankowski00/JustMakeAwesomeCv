using System.Globalization;

namespace Jmac.Desktop.Core.Settings;

public enum AppTheme
{
    System,
    Light,
    Dark,
}

/// <summary>The interface language; System follows the operating system (Polish when it is Polish, English otherwise).</summary>
public enum AppLanguage
{
    System,
    English,
    Polish,
}

/// <summary>
/// The user's preferences on this computer; <see cref="WorkingFolder"/> holds the offer folders, <see cref="WebBaseUrl"/>
/// is the web app (CVs are edited and tailored there).
/// </summary>
public sealed record AppSettings(AppTheme Theme, AppLanguage Language, Uri ApiBaseUrl, string WorkingFolder, Uri WebBaseUrl)
{
    /// <summary>The culture of the interface for <paramref name="systemCulture"/>.</summary>
    public CultureInfo Culture(CultureInfo systemCulture)
    {
        ArgumentNullException.ThrowIfNull(systemCulture);
        return Language switch
        {
            AppLanguage.Polish => CultureInfo.GetCultureInfo("pl-PL"),
            AppLanguage.English => CultureInfo.GetCultureInfo("en-US"),
            _ => systemCulture.TwoLetterISOLanguageName == "pl" ? CultureInfo.GetCultureInfo("pl-PL") : CultureInfo.GetCultureInfo("en-US"),
        };
    }
}

/// <summary>Stores small values on this computer (the local database).</summary>
public interface ISettingsStore
{
    Task<string?> GetAsync(string key, CancellationToken cancellationToken);

    Task SetAsync(string key, string? value, CancellationToken cancellationToken);
}

/// <summary>Reads and saves <see cref="AppSettings"/>; unknown or missing values fall back to the defaults.</summary>
public sealed class SettingsService(ISettingsStore store, Uri defaultApiBaseUrl, string defaultWorkingFolder, Uri? defaultWebBaseUrl = null)
{
    private const string WebBaseUrlKey = "web.baseUrl";

    /// <summary>The build's web app; without one, the API's address (a server that serves both).</summary>
    private readonly Uri _defaultWeb = defaultWebBaseUrl ?? defaultApiBaseUrl;

    private const string ThemeKey = "app.theme";
    private const string LanguageKey = "app.language";
    private const string ApiBaseUrlKey = "api.baseUrl";
    private const string WorkingFolderKey = "files.workingFolder";
    private const string FirstRunDoneKey = "local.firstRunDone";

    /// <summary>Whether the local edition's first-run page was saved on this computer.</summary>
    public async Task<bool> IsFirstRunDoneAsync(CancellationToken cancellationToken) =>
        await store.GetAsync(FirstRunDoneKey, cancellationToken) == "true";

    public Task MarkFirstRunDoneAsync(CancellationToken cancellationToken) => store.SetAsync(FirstRunDoneKey, "true", cancellationToken);

    /// <summary>The folder of the offer folders (used by the file sync without a restart).</summary>
    public async Task<string> GetWorkingFolderAsync(CancellationToken cancellationToken) =>
        IsWorkingFolder(await store.GetAsync(WorkingFolderKey, cancellationToken), out var folder) ? folder : defaultWorkingFolder;

    public async Task<AppSettings> LoadAsync(CancellationToken cancellationToken)
    {
        var theme = Enum.TryParse<AppTheme>(await store.GetAsync(ThemeKey, cancellationToken), out var t) && Enum.IsDefined(t) ? t : AppTheme.System;
        var language = Enum.TryParse<AppLanguage>(await store.GetAsync(LanguageKey, cancellationToken), out var l) && Enum.IsDefined(l) ? l : AppLanguage.System;
        var api = IsApiAddress(await store.GetAsync(ApiBaseUrlKey, cancellationToken), out var url) ? url : defaultApiBaseUrl;
        var web = IsApiAddress(await store.GetAsync(WebBaseUrlKey, cancellationToken), out var webUrl) ? webUrl : _defaultWeb;
        return new AppSettings(theme, language, api, await GetWorkingFolderAsync(cancellationToken), web);
    }

    public async Task SaveAsync(AppSettings settings, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(settings);
        await store.SetAsync(ThemeKey, settings.Theme.ToString(), cancellationToken);
        await store.SetAsync(LanguageKey, settings.Language.ToString(), cancellationToken);
        await store.SetAsync(ApiBaseUrlKey, settings.ApiBaseUrl == defaultApiBaseUrl ? null : settings.ApiBaseUrl.AbsoluteUri, cancellationToken);
        await store.SetAsync(WorkingFolderKey, settings.WorkingFolder == defaultWorkingFolder ? null : settings.WorkingFolder, cancellationToken);
        await store.SetAsync(WebBaseUrlKey, settings.WebBaseUrl == _defaultWeb ? null : settings.WebBaseUrl.AbsoluteUri, cancellationToken);
    }

    /// <summary>A full path of a folder on this computer (it is created when needed).</summary>
    public static bool IsWorkingFolder(string? value, out string folder)
    {
        folder = null!;
        var trimmed = value?.Trim();
        if (string.IsNullOrEmpty(trimmed) || !Path.IsPathFullyQualified(trimmed) || trimmed.IndexOfAny(Path.GetInvalidPathChars()) >= 0)
        {
            return false;
        }

        folder = Path.TrimEndingDirectorySeparator(Path.GetFullPath(trimmed));
        return true;
    }

    /// <summary>An absolute http(s) address without a query or fragment.</summary>
    public static bool IsApiAddress(string? value, out Uri url)
    {
        url = null!;
        if (!Uri.TryCreate(value?.Trim(), UriKind.Absolute, out var parsed)
            || (parsed.Scheme != Uri.UriSchemeHttps && parsed.Scheme != Uri.UriSchemeHttp)
            || parsed.Query.Length > 0 || parsed.Fragment.Length > 0)
        {
            return false;
        }

        url = parsed;
        return true;
    }
}
