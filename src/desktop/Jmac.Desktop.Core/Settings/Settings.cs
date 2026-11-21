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

/// <summary>The user's preferences on this computer.</summary>
public sealed record AppSettings(AppTheme Theme, AppLanguage Language, Uri ApiBaseUrl)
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
public sealed class SettingsService(ISettingsStore store, Uri defaultApiBaseUrl)
{
    private const string ThemeKey = "app.theme";
    private const string LanguageKey = "app.language";
    private const string ApiBaseUrlKey = "api.baseUrl";

    public async Task<AppSettings> LoadAsync(CancellationToken cancellationToken)
    {
        var theme = Enum.TryParse<AppTheme>(await store.GetAsync(ThemeKey, cancellationToken), out var t) && Enum.IsDefined(t) ? t : AppTheme.System;
        var language = Enum.TryParse<AppLanguage>(await store.GetAsync(LanguageKey, cancellationToken), out var l) && Enum.IsDefined(l) ? l : AppLanguage.System;
        var api = IsApiAddress(await store.GetAsync(ApiBaseUrlKey, cancellationToken), out var url) ? url : defaultApiBaseUrl;
        return new AppSettings(theme, language, api);
    }

    public async Task SaveAsync(AppSettings settings, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(settings);
        await store.SetAsync(ThemeKey, settings.Theme.ToString(), cancellationToken);
        await store.SetAsync(LanguageKey, settings.Language.ToString(), cancellationToken);
        await store.SetAsync(ApiBaseUrlKey, settings.ApiBaseUrl == defaultApiBaseUrl ? null : settings.ApiBaseUrl.AbsoluteUri, cancellationToken);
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
