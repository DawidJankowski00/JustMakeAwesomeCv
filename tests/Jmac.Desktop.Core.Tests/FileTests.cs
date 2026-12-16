using Jmac.Desktop.Core.Accounts;
using Jmac.Desktop.Core.Files;
using Jmac.Desktop.Core.Offers;
using Jmac.Desktop.Core.Settings;
using Jmac.Desktop.Core.Sync;
using Jmac.Desktop.Core.ViewModels;

namespace Jmac.Desktop.Core.Tests;

public sealed class OfferFolderNamesTests
{
    [Fact]
    public void Names_an_offer_folder_by_the_day_company_and_title()
    {
        var offer = OfferData.Summary("Python Developer", "Company X") with
        {
            CreatedAt = new DateTimeOffset(2026, 11, 18, 12, 0, 0, TimeSpan.Zero),
        };

        Assert.Equal("2026-11-18 Company X - Python Developer", OfferFolderNames.For(offer));
    }

    [Theory]
    [InlineData("C#/.NET: Senior?", "C# .NET Senior")]
    [InlineData("  Tester   \t QA  ", "Tester QA")]
    [InlineData("Ends with dots...", "Ends with dots")]
    [InlineData("<>|", "_")]
    public void Cleans_names_for_windows_and_macos(string name, string cleaned) =>
        Assert.Equal(cleaned, OfferFolderNames.Clean(name));

    [Fact]
    public void Keeps_offer_folder_names_short()
    {
        var offer = OfferData.Summary(new string('x', 300), "Acme");

        Assert.Equal(OfferFolderNames.MaxLength, OfferFolderNames.For(offer).Length);
    }

    [Fact]
    public void Names_the_copy_from_this_computer_in_a_conflict()
    {
        using var culture = new UiCulture("pl-PL");

        Assert.Equal(
            "CV Ada (conflict – LAPTOP 2026-11-22).pdf",
            OfferFolderNames.Conflict("CV Ada.pdf", "LAPTOP", new DateTimeOffset(2026, 11, 22, 12, 0, 0, TimeSpan.Zero)));
    }

    [Theory]
    [InlineData("CON", true)]
    [InlineData("nul.txt", true)]
    [InlineData("Com1.pdf", true)]
    [InlineData("LPT9", true)]
    [InlineData("COM0", false)]
    [InlineData("Console.pdf", false)]
    [InlineData("CV.pdf", false)]
    public void Knows_the_device_names_windows_does_not_allow(string name, bool reserved) =>
        Assert.Equal(reserved, OfferFolderNames.IsReserved(name));

    [Fact]
    public void Never_names_a_folder_after_a_device()
    {
        Assert.Equal("CON_", OfferFolderNames.Clean("CON"));
        Assert.Equal("Aux_", OfferFolderNames.Clean("Aux."));
    }

    [Fact]
    public void Keeps_a_conflict_name_within_the_servers_limit()
    {
        var name = OfferFolderNames.Conflict(new string('x', 250) + ".pdf", "A-VERY-LONG-COMPUTER-NAME", DateTimeOffset.UnixEpoch);

        Assert.True(name.Length <= OfferFolderNames.MaxConflictNameLength, $"{name.Length} characters");
        Assert.EndsWith(".pdf", name, StringComparison.Ordinal);
        Assert.True(Jmac.SharedKernel.Files.FileRules.IsAllowedFileName(name));
    }

    [Theory]
    [InlineData("~$CV.docx", true)]
    [InlineData(".DS_Store", true)]
    [InlineData(".jmac.json", true)]
    [InlineData("draft.tmp", true)]
    [InlineData(".jmac-1.part", true)]
    [InlineData("Thumbs.db", true)]
    [InlineData("desktop.ini", true)]
    [InlineData("CV.pdf", false)]
    public void Skips_temporary_and_system_files(string name, bool ignored) =>
        Assert.Equal(ignored, OfferFolderNames.IsIgnored(name));
}

public sealed class WorkingFolderSettingsTests
{
    private static readonly string DefaultFolder = Path.Combine(Path.GetTempPath(), "jmac-work");
    private static readonly string OtherFolder = Path.Combine(Path.GetTempPath(), "jmac-other");

    private readonly MemorySettingsStore _store = new();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Saves_another_working_folder_and_falls_back_to_the_default()
    {
        var service = new SettingsService(_store, new Uri("https://api.example.com/"), DefaultFolder);
        Assert.Equal(DefaultFolder, await service.GetWorkingFolderAsync(Ct));

        await service.SaveAsync(await service.LoadAsync(Ct) with { WorkingFolder = OtherFolder }, Ct);
        Assert.Equal(OtherFolder, await service.GetWorkingFolderAsync(Ct));

        _store.Values["files.workingFolder"] = "relative/folder";
        Assert.Equal(DefaultFolder, await service.GetWorkingFolderAsync(Ct));
    }

    [Theory]
    [InlineData("relative")]
    [InlineData("")]
    [InlineData("   ")]
    public void Takes_only_a_full_path(string value) => Assert.False(SettingsService.IsWorkingFolder(value, out _));

    [Fact]
    public async Task Refuses_a_working_folder_that_is_not_a_full_path()
    {
        using var culture = new UiCulture("en-US");
        var model = new SettingsViewModel(new SettingsService(_store, new Uri("https://api.example.com/"), DefaultFolder), new FakeThemes());
        await model.LoadCommand.ExecuteAsync(null);

        model.WorkingFolder = "Documents";
        await model.SaveWorkingFolderCommand.ExecuteAsync(null);

        Assert.Equal(("Enter the full path of a folder.", true), (model.WorkingFolderNote.Text, model.WorkingFolderNote.IsError));
        Assert.False(_store.Values.ContainsKey("files.workingFolder"));
    }
}

public sealed class OfferFilesPanelTests : IDisposable
{
    private readonly UiCulture _culture = new("en-US");
    private readonly MemoryOfferStore _store = new();
    private readonly FakeOfferClient _client = new();
    private readonly FakeNetwork _network = new();
    private readonly MemoryPendingChanges _queue = new();
    private readonly FakeOfferFiles _files = new();
    private readonly FakeShell _shell = new();
    private readonly FakeAuth _auth = new() { Current = new Account("ada@example.com", "Ada", SignInMethod.Development) };

    public void Dispose() => _culture.Dispose();

    private OffersViewModel Create() =>
        new(_store, TestSync.Create(_store, _queue, _client, _network), _queue, _client, _network, new FakeNavigator(), _auth, _shell, _files, TestSync.MainCvs());

    [Fact]
    public async Task Shows_the_folders_and_files_of_the_selected_offer_and_opens_them()
    {
        var offer = OfferData.Detail(OfferData.Summary("Developer", "Acme"));
        _client.Offers[offer.Summary.Id] = offer;
        var folderId = Guid.NewGuid();
        _files.Views[offer.Summary.Id] = new OfferFilesView(
            "C:/work/Offers/2026-11-01 Acme - Developer",
            [
                new FolderEntry(folderId, "01 CV", "C:/work/Offers/2026-11-01 Acme - Developer/01 CV", false,
                    [new FileEntry("CV.pdf", "C:/work/Offers/2026-11-01 Acme - Developer/01 CV/CV.pdf", FileState.Waiting)]),
            ]);
        var model = Create();
        await model.LoadCommand.ExecuteAsync(null);

        model.Selected = model.Offers.Single();
        await model.DetailTask;

        var folder = Assert.Single(model.Folders);
        var file = Assert.Single(folder.Files);
        Assert.Equal("not sent yet", file.State);
        Assert.Equal("CV.pdf, not sent yet", file.AccessibleName);

        await model.OpenFileCommand.ExecuteAsync(file);
        await model.OpenOfferFolderCommand.ExecuteAsync(null);
        await model.ToggleLocalOnlyCommand.ExecuteAsync(folder);

        Assert.Equal((folderId, true), Assert.Single(_files.LocalOnly));
        Assert.Equal("01 CV, Only on this computer", folder.LocalOnlyAccessibleName);
    }

    [Fact]
    public async Task Opens_files_and_the_offer_folder_that_are_there_and_reads_the_list_again_for_one_that_is_gone()
    {
        var offer = OfferData.Detail(OfferData.Summary("Developer", "Acme"));
        _client.Offers[offer.Summary.Id] = offer;
        var folder = Directory.CreateTempSubdirectory("jmac-panel-").FullName;
        try
        {
            var present = Path.Combine(folder, "CV.pdf");
            await File.WriteAllTextAsync(present, "%PDF", TestContext.Current.CancellationToken);
            _files.Views[offer.Summary.Id] = new OfferFilesView(folder,
            [
                new FolderEntry(Guid.NewGuid(), "01 CV", folder, false,
                    [new FileEntry("CV.pdf", present, FileState.Synced), new FileEntry("Gone.pdf", Path.Combine(folder, "Gone.pdf"), FileState.Synced)]),
            ]);
            var model = Create();
            await model.LoadCommand.ExecuteAsync(null);
            model.Selected = model.Offers.Single();
            await model.DetailTask;

            await model.OpenFileCommand.ExecuteAsync(model.Folders[0].Files[0]);
            await model.OpenOfferFolderCommand.ExecuteAsync(null);
            await model.OpenFileCommand.ExecuteAsync(model.Folders[0].Files[1]);

            Assert.Equal(["path:" + present, "path:" + folder], _shell.Calls);
            Assert.Equal("It is no longer there; the list shows what is in the folder now.", model.DetailMessage);
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    [Fact]
    public async Task Says_when_an_offer_has_no_folder_yet()
    {
        var offer = OfferData.Detail(OfferData.Summary("Developer", "Acme"));
        _client.Offers[offer.Summary.Id] = offer;
        var model = Create();
        await model.LoadCommand.ExecuteAsync(null);
        model.Selected = model.Offers.Single();
        await model.DetailTask;

        Assert.False(model.HasFolders);
        Assert.Null(model.OfferFolderPath);
    }
}

public sealed class OfferSyncFileTests : IDisposable
{
    private readonly FakeServer _server = new();
    private readonly MemoryOfferStore _store = new();
    private readonly MemoryPendingChanges _queue = new();
    private readonly MemorySettingsStore _settings = new();
    private readonly FakeNetwork _network = new();
    private readonly RecordingFileSync _files = new();
    private readonly ServerLink _link;
    private readonly OfferSync _sync;

    public OfferSyncFileTests()
    {
        _link = new ServerLink(_server);
        _sync = new OfferSync(_store, _queue, _link, _link, _settings, _network, TimeProvider.System, _files);
    }

    public void Dispose() => _sync.Dispose();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Reads_the_feed_again_once_to_get_the_folders_and_files_an_older_app_skipped()
    {
        _server.Create(new NewOffer(null, "Developer", "Acme", null, WorkMode.Remote, null, StageId.Applied), Guid.NewGuid());
        _settings.Values[OfferSync.TokenKey] = "1";

        await _sync.SyncAsync(Ct);
        await _sync.SyncAsync(Ct);

        Assert.Contains("changes:", _link.Calls);
        Assert.Equal(1, _link.Calls.Count(c => c == "changes:"));
        Assert.Equal(OfferSync.FeedVersion, _settings.Values[OfferSync.FeedVersionKey]);
    }

    [Fact]
    public async Task Syncs_the_files_after_the_offers_and_reports_their_problems()
    {
        var offerId = Guid.NewGuid();
        _files.Problems = [new FileProblem(FileProblemKind.Conflict, offerId, "CV.pdf"), new FileProblem(FileProblemKind.Refused, offerId, "fake.pdf")];

        var result = await _sync.SyncAsync(Ct);

        Assert.Equal(
            [new SyncProblem(SyncProblemKind.FileConflict, offerId, "CV.pdf"), new SyncProblem(SyncProblemKind.FileRefused, offerId, "fake.pdf")],
            result.Problems);
        Assert.Equal(["apply", "sync"], _files.Calls);
    }

    [Fact]
    public async Task Clearing_the_local_copy_forgets_the_files_too()
    {
        await _sync.ClearLocalCopyAsync(Ct);

        Assert.Equal(["clear"], _files.Calls);
    }

    [Fact]
    public async Task Shows_file_problems_in_the_list_status()
    {
        using var culture = new UiCulture("en-US");
        var client = new FakeOfferClient();
        var files = new RecordingFileSync { Problems = [new FileProblem(FileProblemKind.Conflict, Guid.NewGuid(), "CV.pdf")] };
        using var sync = new OfferSync(_store, _queue, client, client, _settings, _network, TimeProvider.System, files);
        var model = new OffersViewModel(_store, sync, _queue, client, _network, new FakeNavigator(),
            new FakeAuth { Current = new Account("ada@example.com", null, SignInMethod.Development) }, new FakeShell(), new FakeOfferFiles(), TestSync.MainCvs());

        await model.RefreshCommand.ExecuteAsync(null);

        Assert.Equal("\"CV.pdf\" was changed here and elsewhere: both versions were kept.", model.Status);
    }

    private sealed class RecordingFileSync : IFileSync
    {
        public List<string> Calls { get; } = [];

        public IReadOnlyList<FileProblem> Problems { get; set; } = [];

        public Task ApplyAsync(IReadOnlyList<RemoteFolder> folders, IReadOnlyList<RemoteFile> files, CancellationToken cancellationToken)
        {
            if (Calls.LastOrDefault() != "apply")
            {
                Calls.Add("apply");
            }

            return Task.CompletedTask;
        }

        public Task<IReadOnlyList<FileProblem>> SyncAsync(CancellationToken cancellationToken)
        {
            Calls.Add("sync");
            return Task.FromResult(Problems);
        }

        public Task ClearAsync(CancellationToken cancellationToken)
        {
            Calls.Add("clear");
            return Task.CompletedTask;
        }
    }
}
