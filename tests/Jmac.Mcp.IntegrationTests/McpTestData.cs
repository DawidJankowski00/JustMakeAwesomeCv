using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Wordprocessing;
using Jmac.Desktop.Core.Accounts;
using Jmac.Desktop.Core.Files;
using Jmac.Desktop.Core.Offers;
using Jmac.Desktop.Core.Settings;
using Jmac.Desktop.Infrastructure;
using Jmac.Desktop.Infrastructure.Local;
using Jmac.Mcp.Tools;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using UglyToad.PdfPig.Core;
using UglyToad.PdfPig.Fonts.Standard14Fonts;
using UglyToad.PdfPig.Writer;

namespace Jmac.Mcp.IntegrationTests;

/// <summary>
/// The desktop app's data as it is on a computer: a real SQLite database made by its migrations in a temporary data folder,
/// and a temporary working folder with offer folders and files.
/// </summary>
public sealed class McpTestData : IAsyncDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("jmac-mcp-").FullName;

    private McpTestData(Action<DesktopOptions>? options, Action<IServiceCollection>? replace)
    {
        DataDirectory = Path.Combine(_root, "data");
        WorkingFolder = Path.Combine(_root, "work");
        Directory.CreateDirectory(WorkingFolder);
        var desktop = new DesktopOptions { DataDirectory = DataDirectory };
        options?.Invoke(desktop);
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddDesktopInfrastructure(desktop);
        services.AddJmacTools(new LocalDataLocation(DataDirectory, available: true));
        replace?.Invoke(services);
        Services = services.BuildServiceProvider();
    }

    public string DataDirectory { get; }

    public string WorkingFolder { get; }

    /// <summary>A folder outside the working folder (for links that lead out of it).</summary>
    public string Outside => Directory.CreateDirectory(Path.Combine(_root, "outside")).FullName;

    public ServiceProvider Services { get; }

    public OfferTools Offers => Services.GetRequiredService<OfferTools>();

    public FileTools Files => Services.GetRequiredService<FileTools>();

    public OfferResources Resources => Services.GetRequiredService<OfferResources>();

    public static Task<McpTestData> CreateAsync(CancellationToken cancellationToken) => CreateAsync(null, null, cancellationToken);

    /// <param name="options">Changes the desktop app's build settings (e.g. the API's address).</param>
    /// <param name="replace">Replaces services after the app's (e.g. the sign-in).</param>
    /// <param name="cancellationToken">Stops the preparation.</param>
    public static async Task<McpTestData> CreateAsync(Action<DesktopOptions>? options, Action<IServiceCollection>? replace, CancellationToken cancellationToken)
    {
        var data = new McpTestData(options, replace);
        await data.Services.MigrateLocalDatabaseAsync(cancellationToken);
        // Saved, as the desktop app's settings page does: another process (the server) reads it from the database.
        var settings = data.Services.GetRequiredService<SettingsService>();
        await settings.SaveAsync((await settings.LoadAsync(cancellationToken)) with { WorkingFolder = data.WorkingFolder }, cancellationToken);

        // Signed in to the desktop app, as the user normally is.
        await data.Services.GetRequiredService<LocalAccountData>().UseAsync(new Account("ada@example.com", "Ada", SignInMethod.Development), cancellationToken);
        await data.Services.GetRequiredService<IOfferStore>().SaveStagesAsync(
        [
            new Stage(StageId.Saved, "Zapisana", "Saved", "#64748b", 1, IsActivePipeline: false, IsTerminal: false),
            new Stage(StageId.Applied, "Aplikowano", "Applied", "#2563eb", 2, IsActivePipeline: true, IsTerminal: false),
            new Stage(StageId.HrContact, "Kontakt HR", "HR contact", "#0891b2", 3, IsActivePipeline: true, IsTerminal: false),
            new Stage(StageId.TechnicalInterview, "Rozmowa techniczna", "Technical interview", "#7c3aed", 5, IsActivePipeline: true, IsTerminal: false),
            new Stage(StageId.Rejected, "Odrzucona", "Rejected", "#dc2626", 8, IsActivePipeline: false, IsTerminal: true),
        ], cancellationToken);
        return data;
    }

    public async Task<OfferSummary> AddOfferAsync(
        string title,
        string company,
        StageId stage = StageId.Saved,
        string? url = null,
        string? description = null,
        string? notes = null,
        OfferSource source = OfferSource.Manual,
        DateTimeOffset? created = null,
        DateTimeOffset? updated = null,
        DateTimeOffset? applied = null,
        string? cv = null,
        CancellationToken cancellationToken = default)
    {
        var now = DateTimeOffset.UtcNow;
        var summary = new OfferSummary(
            Guid.CreateVersion7(), title, company, "Warszawa", WorkMode.Hybrid, source, url, stage, applied,
            15000, 20000, "PLN", SalaryPeriod.Month, null, "en", created ?? now, updated ?? created ?? now);
        await Services.GetRequiredService<IOfferStore>().SaveAsync(
            new OfferDetail(summary, "B2B", "Senior", description, null, null, notes, ETag: null, cv), cancellationToken);
        return summary;
    }

    /// <summary>A folder of an offer, as the file sync leaves it: in the database and on disk.</summary>
    public async Task<string> AddFolderAsync(Guid offerId, string name, FolderKind kind = FolderKind.Custom, bool localOnly = false, CancellationToken cancellationToken = default)
    {
        var offerDirectory = $"offer-{offerId:N}";
        await using var db = await Services.GetRequiredService<IDbContextFactory<LocalDbContext>>().CreateDbContextAsync(cancellationToken);
        if (!await db.OfferDirectories.AnyAsync(d => d.OfferId == offerId, cancellationToken))
        {
            db.OfferDirectories.Add(new LocalOfferDirectory { OfferId = offerId, Name = offerDirectory });
        }

        db.Folders.Add(new LocalFolder { Id = Guid.CreateVersion7(), OfferId = offerId, Name = name, Kind = kind, DirectoryName = name, LocalOnly = localOnly });
        await db.SaveChangesAsync(cancellationToken);
        return Directory.CreateDirectory(Path.Combine(WorkingFolder, "Offers", offerDirectory, name)).FullName;
    }

    public static void WritePdf(string path, params string[] pages)
    {
        var builder = new PdfDocumentBuilder();
        var font = builder.AddStandard14Font(Standard14Font.Helvetica);
        foreach (var text in pages)
        {
            builder.AddPage(UglyToad.PdfPig.Content.PageSize.A4).AddText(text, 12, new PdfPoint(40, 750), font);
        }

        File.WriteAllBytes(path, builder.Build());
    }

    public static void WriteDocx(string path, params string[] paragraphs)
    {
        using var document = WordprocessingDocument.Create(path, DocumentFormat.OpenXml.WordprocessingDocumentType.Document);
        var body = new Body();
        foreach (var text in paragraphs)
        {
            var run = new Run();
            run.AppendChild(new Text(text));
            var paragraph = new Paragraph();
            paragraph.AppendChild(run);
            body.AppendChild(paragraph);
        }

        var main = document.AddMainDocumentPart();
        main.Document = new Document();
        main.Document.AppendChild(body);
    }

    public async ValueTask DisposeAsync()
    {
        await Services.DisposeAsync();
        // SQLite keeps its pool open until cleared.
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        Directory.Delete(_root, recursive: true);
    }
}
