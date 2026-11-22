using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using Jmac.Api.IntegrationTests.Infrastructure;
using Jmac.Desktop.Core.Cvs;
using Jmac.Desktop.Core.Import;
using Jmac.Desktop.Core.Offers;
using Jmac.Desktop.Infrastructure.Api;
using Jmac.Desktop.Infrastructure.Import;
using Microsoft.Extensions.DependencyInjection;
using WireMock.Matchers;
using WireMock.RequestBuilders;
using WireMock.ResponseBuilders;

namespace Jmac.Desktop.Infrastructure.IntegrationTests;

/// <summary>
/// The import of the old app (an anonymized copy of its folders) and the main CVs, against the real API, Azurite and
/// the faked PDF renderer.
/// </summary>
public sealed class ImportTests(ApiFactory factory) : IAsyncLifetime
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { Converters = { new JsonStringEnumConverter() } };

    private readonly string _token = TestTokens.For($"desktop-import-{Guid.NewGuid():N}", "Ada", "ada@example.com");
    private readonly string _old = Directory.CreateTempSubdirectory("jmac-old-app-").FullName;
    private DesktopApp _app = null!;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private IOldOffersImporter Importer => _app.Services.GetRequiredService<IOldOffersImporter>();

    private string OffersFolder => Path.Combine(_old, "CVs");

    private string MainCvsFolder => Path.Combine(_old, "masters");

    public async ValueTask InitializeAsync()
    {
        _app = await DesktopApp.StartAsync(factory, _token, null, Ct);

        // A copy, so the folders' dates are those of this run and nothing of the fixture changes.
        var fixture = Path.Combine(AppContext.BaseDirectory, "fixtures", "offers-admin");
        foreach (var file in Directory.EnumerateFiles(fixture, "*", SearchOption.AllDirectories))
        {
            var target = Path.Combine(_old, Path.GetRelativePath(fixture, file));
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.Copy(file, target);
        }
    }

    public async ValueTask DisposeAsync()
    {
        await _app.DisposeAsync();
        Directory.Delete(_app.Folder, recursive: true);
        Directory.Delete(_old, recursive: true);
    }

    private HttpClient Web()
    {
        var web = factory.CreateClient();
        web.DefaultRequestHeaders.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", _token);
        return web;
    }

    private async Task<List<JsonElement>> ServerOffersAsync()
    {
        using var web = Web();
        var page = await web.GetFromJsonAsync<JsonElement>(new Uri("/api/v1/offers?limit=100", UriKind.Relative), Json, Ct);
        return [.. page.GetProperty("items").EnumerateArray()];
    }

    private async Task<List<FileDto>> ServerFilesAsync(Guid offerId)
    {
        using var web = Web();
        return (await web.GetFromJsonAsync<List<FileDto>>(new Uri($"/api/v1/offers/{offerId}/files", UriKind.Relative), Json, Ct))!;
    }

    private async Task<List<CvSummaryDto>> ServerCvsAsync()
    {
        using var web = Web();
        return (await web.GetFromJsonAsync<List<CvSummaryDto>>(new Uri("/api/v1/cvs", UriKind.Relative), Json, Ct))!;
    }

    private async Task<List<ImportResult>> ImportAllAsync()
    {
        var scan = await Importer.ScanAsync(OffersFolder, MainCvsFolder, Ct);
        var results = new List<ImportResult>();
        foreach (var candidate in scan.Offers)
        {
            results.Add(await Importer.ImportAsync(candidate, Ct));
        }

        return results;
    }

    [Fact]
    public async Task Reads_both_formats_and_shows_what_will_be_imported()
    {
        var scan = await Importer.ScanAsync(OffersFolder, MainCvsFolder, Ct);

        Assert.Equal(["Acme Software_Python Developer", "Beta Corp_Fullstack Developer (.NET)", "Gamma Labs_QA Engineer"], scan.Offers.Select(o => o.Offer.FolderName));
        var acme = scan.Offers[0];
        Assert.Equal((StageId.TechnicalInterview, "Acme Software", "Python Developer"), (acme.Offer.Stage, acme.Offer.Company, acme.Offer.Title));
        Assert.Equal(["Jan_Testowy_CV.pdf"], acme.Files);
        Assert.Equal(["cv-acme-python.json"], acme.Cvs);
        var beta = scan.Offers[1];
        Assert.Equal(("Beta Corp", "Fullstack Developer (.NET)", WorkMode.Hybrid), (beta.Offer.Company, beta.Offer.Title, beta.Offer.WorkMode));
        Assert.Equal(["notatki.md"], beta.Files);
        Assert.Equal(["narzedzie.exe"], beta.Skipped);
        Assert.Equal(["import.warning.noInfo"], scan.Offers[2].Offer.Warnings);
        Assert.Equal(3, scan.MainCvFiles.Count);
    }

    [Fact]
    public async Task Imports_the_offers_with_their_files_cvs_and_the_main_cvs()
    {
        var results = await ImportAllAsync();
        var copied = await Importer.CopyMainCvsAsync(MainCvsFolder, Ct);

        Assert.All(results, result => Assert.Equal(ImportOutcome.Imported, result.Outcome));
        Assert.Equal([1, 1, 1], results.Select(r => r.FilesAdded));
        Assert.Equal([1, 0, 0], results.Select(r => r.CvsAdded));
        Assert.Equal(3, copied);

        var offers = await ServerOffersAsync();
        Assert.Equal(3, offers.Count);
        var acme = offers.Single(o => o.GetProperty("company").GetString() == "Acme Software");
        Assert.Equal("TechnicalInterview", acme.GetProperty("stage").GetString());
        Assert.Equal(new DateTimeOffset(new DateTime(2026, 10, 14, 9, 30, 0, DateTimeKind.Local)), acme.GetProperty("appliedAt").GetDateTimeOffset());
        var acmeId = acme.GetProperty("id").GetGuid();
        var acmeFile = Assert.Single(await ServerFilesAsync(acmeId));
        Assert.Equal("Jan_Testowy_CV.pdf", acmeFile.FileName);
        var cv = Assert.Single(await ServerCvsAsync());
        Assert.Equal(("cv-acme-python", acmeId), (cv.Name, cv.SourceOfferId!.Value));

        var mainCvs = Path.Combine(_app.Folder, "work", OffersAdminImporter.MainCvsDirectory);
        Assert.True(File.Exists(Path.Combine(mainCvs, "archiwum", "CV_PL_20261105_195633.pdf")));

        // The sync brings the offers and their files to the working folder.
        await _app.Sync.SyncAsync(Ct);
        var folder = await _app.Services.GetRequiredService<Core.Files.IOfferFiles>().GetAsync(acmeId, Ct);
        Assert.Contains(folder.Folders.SelectMany(f => f.Files), f => f.Name == "Jan_Testowy_CV.pdf");
    }

    [Fact]
    public async Task Importing_again_adds_nothing()
    {
        await ImportAllAsync();
        await Importer.CopyMainCvsAsync(MainCvsFolder, Ct);

        var again = await ImportAllAsync();
        var copied = await Importer.CopyMainCvsAsync(MainCvsFolder, Ct);

        Assert.All(again, result => Assert.Equal(ImportOutcome.AlreadyImported, result.Outcome));
        Assert.All(again, result => Assert.Equal((0, 0), (result.FilesAdded, result.CvsAdded)));
        Assert.Equal(0, copied);
        Assert.Equal(3, (await ServerOffersAsync()).Count);
        Assert.Single(await ServerCvsAsync());
    }

    [Fact]
    public async Task Leaves_out_a_posting_saved_in_the_new_app_already()
    {
        await _app.Client.CreateAsync(
            new NewOffer("https://justjoin.it/job-offer/acme-software-python-developer-gdansk", "Python Developer", "Acme", null, WorkMode.Remote, null, StageId.Saved),
            Guid.CreateVersion7(),
            Ct);

        var results = await ImportAllAsync();

        Assert.Equal([ImportOutcome.Duplicate, ImportOutcome.Imported, ImportOutcome.Imported], results.Select(r => r.Outcome));
        Assert.Equal(3, (await ServerOffersAsync()).Count);
        Assert.Empty(await ServerCvsAsync());
    }

    [Fact]
    public async Task Chooses_the_main_cv_and_keeps_the_pdf_of_a_version_here()
    {
        await ImportAllAsync();
        var client = _app.Services.GetRequiredService<ICvClient>();
        var cv = Assert.Single(await client.GetCvsAsync(Ct));
        var marker = $"pdf-{Guid.NewGuid():N}";
        factory.PdfRenderer.Given(Request.Create().UsingPost().WithPath("/render").WithBody(new WildcardMatcher("*Jan Testowy*")))
            .RespondWith(Response.Create().WithStatusCode(200).WithHeader("Content-Type", "application/pdf").WithBody($"%PDF-1.7\n{marker}\n%%EOF"));

        await client.SetMainAsync(cv.Language, cv.Id, Ct);
        var version = Assert.Single(await client.GetVersionsAsync(cv.Id, Ct));
        var pdfs = _app.Services.GetRequiredService<ICvPdfs>();
        var path = await pdfs.GetAsync(cv.Id, version, Ct);

        Assert.True(Assert.Single(await client.GetCvsAsync(Ct)).IsMain);
        Assert.Contains(marker, await File.ReadAllTextAsync(path, Ct), StringComparison.Ordinal);
        Assert.Equal(path, await pdfs.GetAsync(cv.Id, version, Ct));
    }
}
