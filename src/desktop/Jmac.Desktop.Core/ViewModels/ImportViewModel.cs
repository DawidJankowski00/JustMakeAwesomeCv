using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Jmac.Desktop.Core.Accounts;
using Jmac.Desktop.Core.Import;
using Jmac.Desktop.Core.Platform;
using Jmac.Desktop.Core.Resources;
using Jmac.Desktop.Core.Sync;
using Jmac.Desktop.Core.Users;

namespace Jmac.Desktop.Core.ViewModels;

/// <summary>An old offer in the preview, and after the import what happened to it.</summary>
public sealed partial class ImportRow(ImportCandidate candidate, string stage) : ObservableObject
{
    public ImportCandidate Candidate { get; } = candidate;

    public string Title => $"{Candidate.Offer.Company} – {Candidate.Offer.Title}";

    public string Details { get; } = string.Join(
        " · ",
        new[]
        {
            stage,
            candidate.Offer.AppliedAt.ToLocalTime().ToString("d", CultureInfo.CurrentCulture),
            Texts.Format("import.files", candidate.Files.Count + candidate.Cvs.Count),
            candidate.Skipped.Count > 0 ? Texts.Format("import.skipped", candidate.Skipped.Count) : null,
        }.Where(part => !string.IsNullOrEmpty(part)));

    public string? Warnings { get; } = candidate.Offer.Warnings.Count == 0 ? null : string.Join(" ", candidate.Offer.Warnings.Select(Texts.Get));

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(AccessibleName))]
    public partial string? Result { get; set; }

    public string AccessibleName => string.Join(", ", new[] { Title, Details, Warnings, Result }.Where(part => !string.IsNullOrEmpty(part)));
}

/// <summary>
/// Imports the old app (Offers_administrator): the offer folders (offers, their stage and date, files, CVMaker CVs)
/// and the main CV PDFs. It shows what would be imported first; importing again adds only what is missing.
/// </summary>
public sealed partial class ImportViewModel(
    IOldOffersImporter importer,
    OfferSync sync,
    INetworkStatus network,
    IAuthService auth,
    INavigator navigator) : ObservableObject
{
    public ObservableCollection<ImportRow> Offers { get; } = [];

    /// <summary>The old offer folders (the old app's "offers_dir", e.g. C:\dev\cv\CVs).</summary>
    [ObservableProperty]
    public partial string OffersFolder { get; set; } = string.Empty;

    /// <summary>The old main CVs ("masters", with "archiwum"); optional.</summary>
    [ObservableProperty]
    public partial string MainCvsFolder { get; set; } = string.Empty;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ImportCommand))]
    public partial bool HasPreview { get; set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ScanCommand), nameof(ImportCommand))]
    public partial bool IsBusy { get; set; }

    [ObservableProperty]
    public partial string? Status { get; set; }

    private ImportScan? _scan;

    /// <summary>The account the preview was made for (the page lives as long as the app, across sign-ins).</summary>
    private string? _scannedFor;

    private string? Account => auth.Current is { } current ? LocalAccountData.Key(current) : null;

    /// <summary>Forgets the preview of another account when the page is shown again.</summary>
    [RelayCommand]
    private void Load()
    {
        if (_scannedFor is not null && _scannedFor != Account)
        {
            Offers.Clear();
            _scan = null;
            _scannedFor = null;
            HasPreview = false;
            OffersFolder = string.Empty;
            MainCvsFolder = string.Empty;
            Status = null;
        }
    }

    [RelayCommand(CanExecute = nameof(CanScan))]
    private async Task ScanAsync(CancellationToken cancellationToken)
    {
        Offers.Clear();
        HasPreview = false;
        _scan = null;
        var offers = OffersFolder.Trim();
        var mainCvs = MainCvsFolder.Trim();
        if (!Path.IsPathFullyQualified(offers) || !Directory.Exists(offers))
        {
            Status = Texts.Get("import.noFolder");
            return;
        }

        if (mainCvs.Length > 0 && (!Path.IsPathFullyQualified(mainCvs) || !Directory.Exists(mainCvs)))
        {
            Status = Texts.Get("import.noMainCvsFolder");
            return;
        }

        IsBusy = true;
        try
        {
            _scan = await importer.ScanAsync(offers, mainCvs.Length > 0 ? mainCvs : null, cancellationToken);
            _scannedFor = Account;
            foreach (var candidate in _scan.Offers)
            {
                Offers.Add(new ImportRow(candidate, Texts.Get($"import.stage.{candidate.Offer.Stage}")));
            }

            HasPreview = _scan.Offers.Count > 0 || _scan.MainCvFiles.Count > 0;
            Status = Texts.Format("import.preview", _scan.Offers.Count, _scan.MainCvFiles.Count)
                + (_scan.Unreadable.Count > 0 ? " " + Texts.Format("import.unreadable", string.Join(", ", _scan.Unreadable)) : string.Empty);
        }
        catch (Exception failure) when (failure is IOException or UnauthorizedAccessException)
        {
            Status = Texts.Get("import.noFolder");
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand(CanExecute = nameof(CanImport), IncludeCancelCommand = true)]
    private async Task ImportAsync(CancellationToken cancellationToken)
    {
        if (_scan is not { } scan || _scannedFor != Account)
        {
            // A preview of another account is never imported into this one.
            Load();
            return;
        }

        if (!network.IsOnline)
        {
            Status = Texts.Get("import.offline");
            return;
        }

        IsBusy = true;
        var counts = new Dictionary<ImportOutcome, int>();
        try
        {
            var done = 0;
            foreach (var row in Offers)
            {
                Status = Texts.Format("import.progress", ++done, Offers.Count);
                ImportResult result;
                try
                {
                    result = await importer.ImportAsync(row.Candidate, cancellationToken);
                }
                catch (ApiRejectedException refused)
                {
                    // One offer the server does not take never stops the others.
                    result = new ImportResult(row.Candidate.Offer.FolderName, ImportOutcome.Refused, 0, 0, [refused.Code ?? "refused"]);
                }

                counts[result.Outcome] = counts.GetValueOrDefault(result.Outcome) + 1;
                row.Result = Describe(result);
            }

            var mainCvs = MainCvsFolder.Trim();
            var copied = scan.MainCvFiles.Count > 0 && mainCvs.Length > 0 ? await importer.CopyMainCvsAsync(mainCvs, cancellationToken) : 0;

            // The new offers and their files come to this computer.
            await sync.SyncAsync(cancellationToken);
            Status = Texts.Format(
                "import.done",
                counts.GetValueOrDefault(ImportOutcome.Imported),
                counts.GetValueOrDefault(ImportOutcome.AlreadyImported),
                counts.GetValueOrDefault(ImportOutcome.Duplicate) + counts.GetValueOrDefault(ImportOutcome.Refused) + counts.GetValueOrDefault(ImportOutcome.DeletedInApp),
                copied);
        }
        catch (ApiUnavailableException)
        {
            Status = Texts.Get("import.unavailable");
        }
        catch (OperationCanceledException)
        {
            Status = Texts.Get("import.cancelled");
        }
        catch (SessionExpiredException)
        {
            await auth.SignOutAsync(CancellationToken.None);
            await navigator.ShowSignInAsync();
        }
        finally
        {
            IsBusy = false;
        }
    }

    private bool CanScan() => !IsBusy;

    private bool CanImport() => !IsBusy && HasPreview;

    private static string Describe(ImportResult result)
    {
        var text = result.Outcome switch
        {
            ImportOutcome.Imported => Texts.Format("import.result.imported", result.FilesAdded, result.CvsAdded),
            ImportOutcome.AlreadyImported => Texts.Format("import.result.already", result.FilesAdded, result.CvsAdded),
            ImportOutcome.Duplicate => Texts.Get("import.result.duplicate"),
            ImportOutcome.DeletedInApp => Texts.Get("import.result.deleted"),
            _ => Texts.Get("import.result.refused"),
        };
        return result.Problems.Count == 0 ? text : $"{text} {Texts.Format("import.result.problems", string.Join(", ", result.Problems.Select(p => p.StartsWith("import.", StringComparison.Ordinal) ? Texts.Get(p) : p)))}";
    }
}
