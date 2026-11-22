using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Jmac.Desktop.Core.Platform;
using Jmac.Desktop.Core.Resources;
using Jmac.Desktop.Core.Settings;

namespace Jmac.Desktop.Core.ViewModels;

/// <summary>A value with its label, for pickers.</summary>
public sealed record Choice<T>(T Value, string Label)
{
    public override string ToString() => Label;
}

/// <summary>
/// Settings of this computer: theme (applied at once), working folder (used by the next sync), language and
/// server address (used after a restart, because the texts and the API client are set up at start-up).
/// </summary>
public sealed partial class SettingsViewModel(SettingsService settings, IThemeApplier themes) : ObservableObject
{
    private AppSettings? _saved;

    public IReadOnlyList<Choice<AppTheme>> Themes { get; } =
        [.. Enum.GetValues<AppTheme>().Select(theme => new Choice<AppTheme>(theme, Texts.Get($"theme.{theme}")))];

    public IReadOnlyList<Choice<AppLanguage>> Languages { get; } =
        [.. Enum.GetValues<AppLanguage>().Select(language => new Choice<AppLanguage>(language, Texts.Get($"language.{language}")))];

    [ObservableProperty]
    public partial Choice<AppTheme>? Theme { get; set; }

    [ObservableProperty]
    public partial Choice<AppLanguage>? Language { get; set; }

    [ObservableProperty]
    public partial string ApiAddress { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string WorkingFolder { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string WebAddress { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string? Error { get; set; }

    [ObservableProperty]
    public partial string? Message { get; set; }

    [RelayCommand]
    private async Task LoadAsync(CancellationToken cancellationToken)
    {
        _saved = await settings.LoadAsync(cancellationToken);
        Theme = Themes.First(choice => choice.Value == _saved.Theme);
        Language = Languages.First(choice => choice.Value == _saved.Language);
        ApiAddress = _saved.ApiBaseUrl.AbsoluteUri;
        WorkingFolder = _saved.WorkingFolder;
        WebAddress = _saved.WebBaseUrl.AbsoluteUri;
        Error = null;
        Message = null;
    }

    [RelayCommand]
    private async Task SaveAsync(CancellationToken cancellationToken)
    {
        Message = null;
        if (!SettingsService.IsApiAddress(ApiAddress, out var api))
        {
            Error = Texts.Get("error.apiAddress");
            return;
        }

        if (!SettingsService.IsWorkingFolder(WorkingFolder, out var folder))
        {
            Error = Texts.Get("error.workingFolder");
            return;
        }

        if (!SettingsService.IsApiAddress(WebAddress, out var web))
        {
            Error = Texts.Get("error.webAddress");
            return;
        }

        Error = null;
        var updated = new AppSettings(Theme?.Value ?? AppTheme.System, Language?.Value ?? AppLanguage.System, api, folder, web);
        await settings.SaveAsync(updated, cancellationToken);
        themes.Apply(updated.Theme);

        var restart = _saved is not null && (_saved.Language != updated.Language || _saved.ApiBaseUrl != updated.ApiBaseUrl);
        Message = Texts.Get(restart ? "settings.restart" : "settings.saved");
        _saved = updated;
    }
}
