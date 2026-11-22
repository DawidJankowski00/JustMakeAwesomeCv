using Jmac.Desktop.Core.Accounts;
using Jmac.Desktop.Core.Cvs;
using Jmac.Desktop.Core.Files;
using Jmac.Desktop.Core.Import;
using Jmac.Desktop.Core.Offers;
using Jmac.Desktop.Core.Users;
using Jmac.Desktop.Core.ViewModels;

namespace Jmac.Desktop.Core.Tests;

/// <summary>Reading the old app's offer folders.</summary>
public sealed class OldOffersTests
{
    private static readonly DateTimeOffset FolderTime = new(2026, 9, 1, 8, 0, 0, TimeSpan.Zero);

    [Fact]
    public void Reads_the_format_the_old_app_writes()
    {
        const string info = """
            Nazwa: Acme_Python Developer
            Status: 🗣️ Rozmowa techniczna
            Link: https://justjoin.it/job-offer/acme-python.
            CV: PL
            Dodano: 2026-10-14 09:30

            --- Treść oferty ---
            Python Developer.
            - FastAPI
            """;

        var offer = OldOffers.Read("Acme_Python Developer", info, FolderTime);

        Assert.Equal("Acme", offer.Company);
        Assert.Equal("Python Developer", offer.Title);
        Assert.Equal(StageId.TechnicalInterview, offer.Stage);
        Assert.Equal("https://justjoin.it/job-offer/acme-python", offer.Url);
        Assert.Equal(new DateTimeOffset(new DateTime(2026, 10, 14, 9, 30, 0, DateTimeKind.Local)), offer.AppliedAt);
        Assert.Equal("Python Developer.\n- FastAPI", offer.Description);
        Assert.Empty(offer.Warnings);
    }

    [Fact]
    public void Reads_the_hand_written_format()
    {
        const string info = """
            Firma: Beta Corp (platforma IoT)
            Stanowisko: Fullstack Developer (.NET)
            Lokalizacja: Gdańsk
            Tryb: hybrydowy
            Widełki: nie podano

            Link do oferty: https://theprotocol.it/szczegoly/praca/x,oferta,1
            Wymagania:
            - C#
            """;

        var offer = OldOffers.Read("Beta_Fullstack", info, FolderTime);

        Assert.Equal("Beta Corp", offer.Company);
        Assert.Equal("Fullstack Developer (.NET)", offer.Title);
        Assert.Equal("Gdańsk", offer.Location);
        Assert.Equal(WorkMode.Hybrid, offer.WorkMode);
        Assert.Equal("https://theprotocol.it/szczegoly/praca/x,oferta,1", offer.Url);
        Assert.Equal(StageId.Applied, offer.Stage);
        Assert.Equal(FolderTime, offer.AppliedAt);
        Assert.StartsWith("Firma: Beta Corp", offer.Description, StringComparison.Ordinal);
    }

    [Fact]
    public void Falls_back_to_the_folder_name_and_says_so()
    {
        var withoutInfo = OldOffers.Read("Gamma Labs_QA Engineer", null, FolderTime);
        var withoutNames = OldOffers.Read("Some offer", "just text", FolderTime);

        Assert.Equal(("Gamma Labs", "QA Engineer"), (withoutInfo.Company, withoutInfo.Title));
        Assert.Equal(["import.warning.noInfo"], withoutInfo.Warnings);
        Assert.Null(withoutInfo.Description);
        Assert.Equal(("Some offer", "Some offer"), (withoutNames.Company, withoutNames.Title));
        Assert.Equal(["import.warning.noTitle"], withoutNames.Warnings);
    }

    [Theory]
    [InlineData("ABAX (norweska platforma IoT: flota, 8 krajów)", "ABAX")]
    [InlineData("Cloudfide sp. z o.o. (data & cloud; remote-first)", "Cloudfide sp. z o.o.")]
    [InlineData("Parleto (Gdańsk; własny SaaS)", "Parleto")]
    [InlineData("Link Group", "Link Group")]
    [InlineData("(bez nazwy)", "(bez nazwy)")]
    public void Keeps_the_companys_name_and_leaves_the_notes_to_the_description(string written, string company)
    {
        var offer = OldOffers.Read("A_B", $"Firma: {written}\nStanowisko: Dev", FolderTime);

        Assert.Equal(company, offer.Company);
        Assert.Contains(written, offer.Description, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("Złożona", StageId.Applied)]
    [InlineData("📞 Kontakt HR", StageId.HrContact)]
    [InlineData("💻 Zadanie rekrutacyjne", StageId.RecruitmentTask)]
    [InlineData("⭐ Etap końcowy", StageId.FinalStage)]
    [InlineData("🎉 Oferta pracy", StageId.JobOffer)]
    [InlineData("✖ Odrzucona", StageId.Rejected)]
    [InlineData("↩ Rezygnacja", StageId.Withdrawn)]
    [InlineData("TechnicalInterview", StageId.TechnicalInterview)]
    public void Maps_the_old_statuses_to_stages(string status, StageId stage) => Assert.Equal(stage, OldOffers.StageFrom(status));

    [Fact]
    public void Imports_an_unknown_status_as_applied_and_says_so()
    {
        var offer = OldOffers.Read("A_B", "Status: Czekam na telefon", FolderTime);

        Assert.Equal(StageId.Applied, offer.Stage);
        Assert.Equal(["import.warning.unknownStatus"], offer.Warnings);
    }

    [Fact]
    public void Shortens_a_text_longer_than_the_server_takes()
    {
        var offer = OldOffers.Read("A_B", new string('x', OldOffers.MaxDescriptionLength + 10), FolderTime);

        Assert.Equal(OldOffers.MaxDescriptionLength, offer.Description!.Length);
        Assert.Contains("import.warning.longText", offer.Warnings);
    }

    [Fact]
    public void Gives_the_same_folder_of_the_same_user_the_same_uuid_v7()
    {
        var user = Guid.NewGuid();
        var id = OldOffers.ImportId(user, "Acme_Python Developer", FolderTime);

        Assert.Equal(id, OldOffers.ImportId(user, " acme_python developer ", FolderTime));
        Assert.Equal(7, id.Version);
        Assert.NotEqual(id, OldOffers.ImportId(Guid.NewGuid(), "Acme_Python Developer", FolderTime));
        Assert.NotEqual(id, OldOffers.ImportId(user, "Acme_Python Developer 2", FolderTime));
        Assert.StartsWith(FolderTime.ToUnixTimeMilliseconds().ToString("x12", System.Globalization.CultureInfo.InvariantCulture), id.ToString("N"), StringComparison.Ordinal);
    }
}

public sealed class ImportViewModelTests : IDisposable
{
    private readonly UiCulture _culture = new("en-US");
    private readonly FakeImporter _importer = new();
    private readonly FakeNetwork _network = new();
    private readonly FakeOfferClient _client = new();
    private readonly string _folder = Directory.CreateTempSubdirectory("jmac-import-").FullName;

    public void Dispose()
    {
        _culture.Dispose();
        Directory.Delete(_folder, recursive: true);
    }

    private ImportViewModel Create() => new(
        _importer,
        TestSync.Create(new MemoryOfferStore(), new MemoryPendingChanges(), _client, _network),
        _network,
        new FakeAuth { Current = new Account("ada@example.com", null, SignInMethod.Development) },
        new FakeNavigator());

    private static string Local(DateTimeOffset time, string format) => time.ToLocalTime().ToString(format, System.Globalization.CultureInfo.CurrentCulture);

    private static ImportCandidate Candidate(string folder, int files = 1) =>
        new(folder, OldOffers.Read(folder, null, DateTimeOffset.UnixEpoch), [.. Enumerable.Range(0, files).Select(i => $"f{i}.pdf")], [], ["x.exe"]);

    [Fact]
    public async Task Shows_what_will_be_imported_and_imports_it()
    {
        _importer.Scan = new ImportScan([Candidate("Acme_Dev"), Candidate("Beta_QA")], ["CV_PL.pdf"], ["Broken"]);
        _importer.Results["Acme_Dev"] = new ImportResult("Acme_Dev", ImportOutcome.Imported, 1, 1, []);
        _importer.Results["Beta_QA"] = new ImportResult("Beta_QA", ImportOutcome.Duplicate, 0, 0, []);
        var model = Create();
        model.OffersFolder = _folder;
        model.MainCvsFolder = _folder;

        await model.ScanCommand.ExecuteAsync(null);

        Assert.Equal(["Acme – Dev", "Beta – QA"], model.Offers.Select(o => o.Title));
        Assert.Equal($"Applied · {Local(DateTimeOffset.UnixEpoch, "d")} · files: 1 · skipped: 1", model.Offers[0].Details);
        Assert.Equal("No info.txt: the folder name is used.", model.Offers[0].Warnings);
        Assert.Equal("Offers to import: 2. Main CV files: 1. Folders that could not be read: Broken.", model.Status);

        await model.ImportCommand.ExecuteAsync(null);

        Assert.Equal("Imported (files: 1, CVs: 1).", model.Offers[0].Result);
        Assert.Equal("Not imported: this posting is already saved.", model.Offers[1].Result);
        Assert.Equal("Imported: 1. Imported before: 0. Not imported: 1. Main CV files copied: 2.", model.Status);
        Assert.Contains("offers", _client.Calls);
    }

    [Fact]
    public async Task Needs_an_existing_folder_and_the_server()
    {
        var model = Create();
        model.OffersFolder = "relative";
        await model.ScanCommand.ExecuteAsync(null);
        Assert.Equal("Enter the full path of an existing folder.", model.Status);
        Assert.False(model.ImportCommand.CanExecute(null));

        _importer.Scan = new ImportScan([Candidate("Acme_Dev")], [], []);
        model.OffersFolder = _folder;
        await model.ScanCommand.ExecuteAsync(null);
        _network.IsOnline = false;
        await model.ImportCommand.ExecuteAsync(null);

        Assert.Equal("Offline: the import needs the server.", model.Status);
        Assert.Empty(_importer.Imported);
    }

    [Fact]
    public async Task Stops_when_the_server_cannot_be_reached_and_names_files_not_imported()
    {
        _importer.Scan = new ImportScan([Candidate("Acme_Dev"), Candidate("Beta_QA")], [], []);
        _importer.Results["Acme_Dev"] = new ImportResult("Acme_Dev", ImportOutcome.AlreadyImported, 0, 0, ["big.pdf", "import.problem.noFolders"]);
        _importer.Failures["Beta_QA"] = new ApiUnavailableException("down");
        var model = Create();
        model.OffersFolder = _folder;
        await model.ScanCommand.ExecuteAsync(null);

        await model.ImportCommand.ExecuteAsync(null);

        Assert.Equal("Imported before (added files: 0, CVs: 0). Not imported: big.pdf, the offer has no folders.", model.Offers[0].Result);
        Assert.StartsWith("The server cannot be reached: the import stopped.", model.Status, StringComparison.Ordinal);
        Assert.False(model.IsBusy);
    }

    private sealed class FakeImporter : IOldOffersImporter
    {
        public ImportScan Scan { get; set; } = new([], [], []);

        public Dictionary<string, ImportResult> Results { get; } = [];

        public Dictionary<string, Exception> Failures { get; } = [];

        public List<string> Imported { get; } = [];

        public Task<ImportScan> ScanAsync(string offersFolder, string? mainCvsFolder, CancellationToken cancellationToken) => Task.FromResult(Scan);

        public Task<ImportResult> ImportAsync(ImportCandidate candidate, CancellationToken cancellationToken)
        {
            Imported.Add(candidate.Offer.FolderName);
            return Failures.TryGetValue(candidate.Offer.FolderName, out var failure)
                ? Task.FromException<ImportResult>(failure)
                : Task.FromResult(Results.GetValueOrDefault(candidate.Offer.FolderName) ?? new ImportResult(candidate.Offer.FolderName, ImportOutcome.Imported, 0, 0, []));
        }

        public Task<int> CopyMainCvsAsync(string mainCvsFolder, CancellationToken cancellationToken) => Task.FromResult(2);
    }
}

public sealed class MainCvsViewModelTests : IDisposable
{
    private readonly UiCulture _culture = new("en-US");
    private readonly FakeCvClient _client = new();
    private readonly FakeCvPdfs _pdfs = new();
    private readonly FakeNetwork _network = new();
    private readonly FakeShell _shell = new();
    private readonly FakeAuth _auth = new() { Current = new Account("ada@example.com", null, SignInMethod.Development) };
    private readonly FakeNavigator _navigator = new();

    public void Dispose()
    {
        _culture.Dispose();
        if (Directory.Exists(_pdfs.Folder))
        {
            Directory.Delete(_pdfs.Folder, recursive: true);
        }
    }

    private MainCvsViewModel Create() => new(_client, _pdfs, _network, _shell, _auth, _navigator);

    private static string Local(DateTimeOffset time, string format) => time.ToLocalTime().ToString(format, System.Globalization.CultureInfo.CurrentCulture);

    private CvSummary Cv(string name, string language, bool main = false, int versions = 2)
    {
        var cv = new CvSummary(Guid.NewGuid(), name, language, main, versions, null, DateTimeOffset.UnixEpoch.AddDays(_client.Cvs.Count));
        _client.Cvs.Add(cv);
        _client.Versions[cv.Id] = [.. Enumerable.Range(1, versions).Select(n => new CvVersion(Guid.NewGuid(), n, "User", n == versions ? "Last" : null, DateTimeOffset.UnixEpoch))];
        return cv;
    }

    [Fact]
    public async Task Shows_the_main_cvs_first_and_makes_another_one_main()
    {
        Cv("Tailored for Acme", "pl");
        var mainPl = Cv("CV PL", "pl", main: true);
        var english = Cv("CV EN", "en");
        var model = Create();

        await model.LoadCommand.ExecuteAsync(null);

        Assert.Equal("CV PL", model.MainPl);
        Assert.Equal("none chosen", model.MainEn);
        Assert.Equal(mainPl.Id, model.Cvs[0].Cv.Id);
        Assert.Equal($"CV PL, Polish, main, version 2 · {Local(mainPl.UpdatedAt, "d")}", model.Cvs[0].AccessibleName);

        model.Selected = model.Cvs.Single(c => c.Cv.Id == english.Id);
        await model.VersionsTask;
        var created = Local(DateTimeOffset.UnixEpoch, "g");
        Assert.Equal([$"Version 2 · {created} Last", $"Version 1 · {created}"], model.Versions.Select(v => v.Label));

        await model.MakeMainCommand.ExecuteAsync(null);

        Assert.Contains($"main:en:{english.Id}", _client.Calls);
        Assert.Equal("CV EN", model.MainEn);
    }

    [Fact]
    public async Task Opens_the_pdf_of_a_version()
    {
        Cv("CV PL", "pl", main: true);
        var model = Create();
        await model.LoadCommand.ExecuteAsync(null);
        model.Selected = model.Cvs[0];
        await model.VersionsTask;

        await model.OpenPdfCommand.ExecuteAsync(model.Versions[0]);

        var opened = Assert.Single(_shell.Calls);
        Assert.StartsWith("path:" + _pdfs.Folder, opened, StringComparison.Ordinal);
        Assert.Null(model.Status);
    }

    [Fact]
    public async Task Says_when_offline_or_when_the_server_fails()
    {
        _network.IsOnline = false;
        var model = Create();
        await model.LoadCommand.ExecuteAsync(null);
        Assert.Equal("Offline: CVs are shown when the server can be reached.", model.Status);
        Assert.Empty(_client.Calls);

        _network.IsOnline = true;
        Cv("CV PL", "pl", main: true);
        await model.LoadCommand.ExecuteAsync(null);
        model.Selected = model.Cvs[0];
        await model.VersionsTask;
        _pdfs.Failure = new ApiRejectedException("cv_content_unprintable", "422");
        await model.OpenPdfCommand.ExecuteAsync(model.Versions[0]);
        Assert.Equal("The server refused the request.", model.Status);

        _client.Failure = new SessionExpiredException("401");
        await model.LoadCommand.ExecuteAsync(null);
        Assert.Equal(["sign-out"], _auth.Calls);
        Assert.Equal(["sign-in"], _navigator.Visits);
    }

    [Fact]
    public async Task Copies_the_main_cv_of_a_language_into_a_folder()
    {
        var folder = Directory.CreateTempSubdirectory("jmac-main-cv-").FullName;
        try
        {
            var main = Cv("Jan Testowy: CV", "pl", main: true, versions: 3);
            var mainCvs = TestSync.MainCvs(_client, _pdfs);

            var first = await mainCvs.CopyToAsync("pl", folder, TestContext.Current.CancellationToken);
            var second = await mainCvs.CopyToAsync("pl", folder, TestContext.Current.CancellationToken);
            var none = await mainCvs.CopyToAsync("en", folder, TestContext.Current.CancellationToken);

            Assert.Equal(Path.Combine(folder, "Jan Testowy CV.pdf"), first);
            Assert.Equal(Path.Combine(folder, "Jan Testowy CV (2).pdf"), second);
            Assert.Null(none);
            Assert.Equal($"%PDF {main.Id} 3", await File.ReadAllTextAsync(first!, TestContext.Current.CancellationToken));
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }
}

public sealed class AddMainCvTests : IDisposable
{
    private readonly UiCulture _culture = new("en-US");
    private readonly MemoryOfferStore _store = new();
    private readonly FakeOfferClient _client = new();
    private readonly FakeNetwork _network = new();
    private readonly MemoryPendingChanges _queue = new();
    private readonly FakeOfferFiles _files = new();
    private readonly FakeCvClient _cvs = new();
    private readonly FakeCvPdfs _pdfs = new();
    private readonly string _folder = Directory.CreateTempSubdirectory("jmac-offer-cv-").FullName;

    public void Dispose()
    {
        _culture.Dispose();
        Directory.Delete(_folder, recursive: true);
        if (Directory.Exists(_pdfs.Folder))
        {
            Directory.Delete(_pdfs.Folder, recursive: true);
        }
    }

    [Fact]
    public async Task Adds_the_main_cv_to_the_offers_cv_folder()
    {
        var offer = OfferData.Detail(OfferData.Summary("Developer", "Acme"));
        _client.Offers[offer.Summary.Id] = offer;
        _files.Views[offer.Summary.Id] = new OfferFilesView(_folder, [new FolderEntry(Guid.NewGuid(), "01 CV", _folder, false, [], FolderKind.Cv)]);
        var cv = new CvSummary(Guid.NewGuid(), "CV PL", "pl", true, 1, null, DateTimeOffset.UnixEpoch);
        _cvs.Cvs.Add(cv);
        _cvs.Versions[cv.Id] = [new CvVersion(Guid.NewGuid(), 1, "User", null, DateTimeOffset.UnixEpoch)];
        var model = new OffersViewModel(_store, TestSync.Create(_store, _queue, _client, _network), _queue, _client, _network, new FakeNavigator(),
            new FakeAuth { Current = new Account("ada@example.com", null, SignInMethod.Development) }, new FakeShell(), _files, TestSync.MainCvs(_cvs, _pdfs));
        await model.LoadCommand.ExecuteAsync(null);
        model.Selected = model.Offers.Single();
        await model.DetailTask;

        await model.AddMainCvCommand.ExecuteAsync("pl");
        Assert.True(File.Exists(Path.Combine(_folder, "CV PL.pdf")));
        Assert.StartsWith("The main CV was added", model.DetailMessage, StringComparison.Ordinal);

        await model.AddMainCvCommand.ExecuteAsync("en");
        Assert.StartsWith("There is no main CV in this language", model.DetailMessage, StringComparison.Ordinal);

        _cvs.Failure = new ApiUnavailableException("down");
        await model.AddMainCvCommand.ExecuteAsync("pl");
        Assert.Equal("The main CV could not be added. Try again later.", model.DetailMessage);
    }
}
