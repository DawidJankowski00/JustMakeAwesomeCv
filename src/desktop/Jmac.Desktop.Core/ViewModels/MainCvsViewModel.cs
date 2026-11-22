using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Jmac.Desktop.Core.Accounts;
using Jmac.Desktop.Core.Cvs;
using Jmac.Desktop.Core.Platform;
using Jmac.Desktop.Core.Resources;
using Jmac.Desktop.Core.Users;

namespace Jmac.Desktop.Core.ViewModels;

/// <summary>A CV in the list: its name, language, version and whether it is the main one.</summary>
public sealed record CvRow(CvSummary Cv, string Language, string Details)
{
    public string Name => Cv.Name;

    public bool IsMain => Cv.IsMain;

    public string AccessibleName => IsMain ? $"{Name}, {Language}, {Texts.Get("cvs.main")}, {Details}" : $"{Name}, {Language}, {Details}";
}

/// <summary>A version of the selected CV.</summary>
public sealed record CvVersionRow(CvVersion Version, string Label)
{
    /// <summary>What a screen reader says for its "Open PDF" button.</summary>
    public string OpenPdfName => $"{Texts.Get("cvs.openPdf")}, {Label}";
}

/// <summary>
/// The main CVs (PL and EN): the user's CVs from the web app, which one is main per language, the versions of the
/// selected CV and their PDFs (printed on the server with the preview's templates, kept on this computer). CVs are
/// edited in the web app.
/// </summary>
public sealed partial class MainCvsViewModel(ICvClient client, ICvPdfs pdfs, INetworkStatus network, IDesktopShell shell, IAuthService auth, INavigator navigator)
    : ObservableObject
{
    public ObservableCollection<CvRow> Cvs { get; } = [];

    public ObservableCollection<CvVersionRow> Versions { get; } = [];

    [ObservableProperty]
    public partial CvRow? Selected { get; set; }

    [ObservableProperty]
    public partial string? MainPl { get; set; }

    [ObservableProperty]
    public partial string? MainEn { get; set; }

    [ObservableProperty]
    public partial bool IsBusy { get; set; }

    /// <summary>Calls running now (loading the versions may outlast loading the list).</summary>
    private int _busy;

    /// <summary>The account the page shows (the page lives as long as the app, across sign-ins).</summary>
    private string? _shownFor;

    [ObservableProperty]
    public partial string? Status { get; set; }

    /// <summary>The selected CV's versions load in the background (tests wait for it).</summary>
    internal Task VersionsTask { get; private set; } = Task.CompletedTask;

    [RelayCommand]
    private async Task LoadAsync(CancellationToken cancellationToken)
    {
        // Another account: nothing of the previous one stays on screen (also offline).
        var account = auth.Current is { } current ? LocalAccountData.Key(current) : null;
        if (account != _shownFor)
        {
            Selected = null;
            Cvs.Clear();
            Versions.Clear();
            MainPl = MainEn = null;
            Status = null;
            _shownFor = account;
        }

        if (!network.IsOnline)
        {
            Status = Texts.Get("cvs.offline");
            return;
        }

        _ = await RunAsync(async () =>
        {
            var cvs = await client.GetCvsAsync(cancellationToken);
            var selected = Selected?.Cv.Id;
            Cvs.Clear();
            foreach (var cv in cvs.OrderByDescending(c => c.IsMain).ThenBy(c => c.Language, StringComparer.Ordinal).ThenByDescending(c => c.UpdatedAt))
            {
                Cvs.Add(Row(cv));
            }

            MainPl = cvs.FirstOrDefault(c => c.IsMain && c.Language == "pl")?.Name ?? Texts.Get("cvs.noMain");
            MainEn = cvs.FirstOrDefault(c => c.IsMain && c.Language == "en")?.Name ?? Texts.Get("cvs.noMain");
            Selected = Cvs.FirstOrDefault(row => row.Cv.Id == selected);
            Status = cvs.Count == 0 ? Texts.Get("cvs.empty") : null;
        });
    }

    /// <summary>Makes the selected CV the main one for its language.</summary>
    [RelayCommand]
    private async Task MakeMainAsync(CvRow? row)
    {
        if ((row ?? Selected) is not { } cv || cv.IsMain)
        {
            return;
        }

        // The list is read again only when the change was made: an error stays on screen.
        if (await RunAsync(() => client.SetMainAsync(cv.Cv.Language, cv.Cv.Id, CancellationToken.None)))
        {
            await LoadAsync(CancellationToken.None);
        }
    }

    /// <summary>Opens the PDF of a version (printed once, then kept on this computer).</summary>
    [RelayCommand]
    private async Task OpenPdfAsync(CvVersionRow? version)
    {
        if (Selected is not { } cv || version is null)
        {
            return;
        }

        _ = await RunAsync(async () =>
        {
            Status = Texts.Get("cvs.printing");
            var path = await pdfs.GetAsync(cv.Cv.Id, version.Version, CancellationToken.None);
            Status = null;
            await shell.OpenPathAsync(path);
        });
    }

    partial void OnSelectedChanged(CvRow? value)
    {
        Versions.Clear();
        if (value is not null)
        {
            VersionsTask = LoadVersionsAsync(value);
        }
    }

    private async Task LoadVersionsAsync(CvRow row) =>
        _ = await RunAsync(async () =>
        {
            var versions = await client.GetVersionsAsync(row.Cv.Id, CancellationToken.None);
            if (Selected != row)
            {
                return;
            }

            Versions.Clear();
            foreach (var version in versions.OrderByDescending(v => v.VersionNo))
            {
                Versions.Add(new CvVersionRow(version, Texts.Format(
                    "cvs.version",
                    version.VersionNo,
                    version.CreatedAt.ToLocalTime().ToString("g", CultureInfo.CurrentCulture),
                    version.ChangeNote ?? string.Empty).Trim()));
            }
        });

    private static CvRow Row(CvSummary cv) => new(
        cv,
        Texts.Get($"cvs.language.{cv.Language}"),
        Texts.Format("cvs.details", cv.CurrentVersionNo, cv.UpdatedAt.ToLocalTime().ToString("d", CultureInfo.CurrentCulture)));

    /// <summary>Runs a call to the server and says what went wrong; true when it succeeded.</summary>
    private async Task<bool> RunAsync(Func<Task> call)
    {
        IsBusy = ++_busy > 0;
        try
        {
            await call();
            return true;
        }
        catch (ApiUnavailableException)
        {
            Status = Texts.Get("cvs.unavailable");
        }
        catch (ApiRejectedException)
        {
            Status = Texts.Get("cvs.refused");
        }
        catch (Exception failure) when (failure is IOException or UnauthorizedAccessException)
        {
            Status = Texts.Get("cvs.fileFailed");
        }
        catch (SessionExpiredException)
        {
            await auth.SignOutAsync(CancellationToken.None);
            await navigator.ShowSignInAsync();
        }
        finally
        {
            IsBusy = --_busy > 0;
        }

        return false;
    }
}
