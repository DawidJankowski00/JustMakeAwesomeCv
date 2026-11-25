using System.Globalization;
using Jmac.Desktop.Core.Accounts;
using Jmac.Desktop.Core.Offers;
using Jmac.Desktop.Core.Platform;
using Jmac.Desktop.Core.Settings;
using Jmac.Desktop.Core.Sync;
using Jmac.Desktop.Core.Users;

namespace Jmac.Desktop.Core.Tests;

internal sealed class FakeAuth : IAuthService
{
    public SignInMethods Methods { get; set; } = new(Microsoft: true, Development: true);

    public Account? Current { get; set; }

    /// <summary>What the next sign-in does: null signs in, otherwise it throws this.</summary>
    public Exception? Failure { get; set; }

    /// <summary>Completes the next sign-in when set (to observe the busy state).</summary>
    public TaskCompletionSource? Gate { get; set; }

    public List<string> Calls { get; } = [];

    public Task<bool> RestoreAsync(CancellationToken cancellationToken) => Task.FromResult(Current is not null);

    public Task<Account> SignInWithMicrosoftAsync(CancellationToken cancellationToken) =>
        SignInAsync("microsoft", new Account("ada@example.com", "Ada", SignInMethod.Microsoft));

    public Task<Account> SignInForDevelopmentAsync(string email, CancellationToken cancellationToken) =>
        SignInAsync($"development:{email}", new Account(email, null, SignInMethod.Development));

    public Task SignOutAsync(CancellationToken cancellationToken)
    {
        Calls.Add("sign-out");
        Current = null;
        return Task.CompletedTask;
    }

    public Task<string?> GetAccessTokenAsync(CancellationToken cancellationToken) => Task.FromResult<string?>(Current is null ? null : "token");

    private async Task<Account> SignInAsync(string call, Account account)
    {
        Calls.Add(call);
        if (Gate is { } gate)
        {
            await gate.Task;
        }

        if (Failure is { } failure)
        {
            throw failure;
        }

        Current = account;
        return account;
    }
}

internal sealed class FakeNavigator : INavigator
{
    public List<string> Visits { get; } = [];

    public Task ShowSignInAsync()
    {
        Visits.Add("sign-in");
        return Task.CompletedTask;
    }

    public Task ShowMainAsync()
    {
        Visits.Add("main");
        return Task.CompletedTask;
    }

    public Task ShowFirstRunAsync()
    {
        Visits.Add("first-run");
        return Task.CompletedTask;
    }

    public Task ShowNewOfferAsync()
    {
        Visits.Add("new-offer");
        return Task.CompletedTask;
    }

    public Task ShowOffersAsync(Guid? selected = null)
    {
        Visits.Add(selected is { } id ? $"offers:{id}" : "offers");
        return Task.CompletedTask;
    }

    public Task ShowAsync(AppPage page)
    {
        Visits.Add($"page:{page}");
        return Task.CompletedTask;
    }
}

internal sealed class FakeShell : IDesktopShell
{
    public List<string> Calls { get; } = [];

    public Task OpenAsync(Uri url)
    {
        Calls.Add($"open:{url}");
        return Task.CompletedTask;
    }

    public Task CopyAsync(string text)
    {
        Calls.Add($"copy:{text}");
        return Task.CompletedTask;
    }

    public Task OpenPathAsync(string path)
    {
        Calls.Add($"path:{path}");
        return Task.CompletedTask;
    }
}

/// <summary>The offer folders on disk as the details panel sees them.</summary>
internal sealed class FakeOfferFiles : Jmac.Desktop.Core.Files.IOfferFiles
{
    public Dictionary<Guid, Jmac.Desktop.Core.Files.OfferFilesView> Views { get; } = [];

    public List<(Guid FolderId, bool LocalOnly)> LocalOnly { get; } = [];

    public Task<Jmac.Desktop.Core.Files.OfferFilesView> GetAsync(Guid offerId, CancellationToken cancellationToken) =>
        Task.FromResult(Views.GetValueOrDefault(offerId) ?? Jmac.Desktop.Core.Files.OfferFilesView.None);

    public Task SetLocalOnlyAsync(Guid folderId, bool localOnly, CancellationToken cancellationToken)
    {
        LocalOnly.Add((folderId, localOnly));
        return Task.CompletedTask;
    }
}

internal sealed class MemoryOfferStore : IOfferStore
{
    public List<Stage> Stages { get; } = [];

    public Dictionary<Guid, OfferDetail> Offers { get; } = [];

    public Task<IReadOnlyList<Stage>> GetStagesAsync(CancellationToken cancellationToken) => Task.FromResult<IReadOnlyList<Stage>>([.. Stages]);

    public Task<IReadOnlyList<OfferSummary>> GetOffersAsync(CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<OfferSummary>>([.. Offers.Values.Select(o => o.Summary)]);

    public Task<OfferDetail?> GetOfferAsync(Guid id, CancellationToken cancellationToken) =>
        Task.FromResult(Offers.TryGetValue(id, out var offer) ? offer : null);

    public Task SaveStagesAsync(IReadOnlyList<Stage> stages, CancellationToken cancellationToken)
    {
        Stages.Clear();
        Stages.AddRange(stages);
        return Task.CompletedTask;
    }

    public Task SaveAsync(OfferDetail offer, CancellationToken cancellationToken)
    {
        Offers[offer.Summary.Id] = offer;
        return Task.CompletedTask;
    }

    public Task RemoveAsync(Guid id, CancellationToken cancellationToken)
    {
        Offers.Remove(id);
        return Task.CompletedTask;
    }

    public Task ClearAsync(CancellationToken cancellationToken)
    {
        Offers.Clear();
        Stages.Clear();
        return Task.CompletedTask;
    }
}

/// <summary>The reminders in memory.</summary>
internal sealed class MemoryReminderStore : IReminderStore
{
    public Dictionary<Guid, Reminder> Reminders { get; } = [];

    public Task<IReadOnlyList<Reminder>> GetForOfferAsync(Guid offerId, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<Reminder>>([.. Reminders.Values.Where(r => r.OfferId == offerId).OrderBy(r => r.DueAt)]);

    public Task<IReadOnlyList<Reminder>> GetOpenAsync(CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<Reminder>>([.. Reminders.Values.Where(r => r.DoneAt is null).OrderBy(r => r.DueAt)]);

    public Task<Reminder?> GetAsync(Guid id, CancellationToken cancellationToken) => Task.FromResult(Reminders.GetValueOrDefault(id));

    public Task SaveAsync(Reminder reminder, CancellationToken cancellationToken)
    {
        Reminders[reminder.Id] = reminder;
        return Task.CompletedTask;
    }

    public Task RemoveAsync(Guid id, CancellationToken cancellationToken)
    {
        Reminders.Remove(id);
        return Task.CompletedTask;
    }

    public Task RemoveForOfferAsync(Guid offerId, CancellationToken cancellationToken)
    {
        foreach (var id in Reminders.Values.Where(r => r.OfferId == offerId).Select(r => r.Id).ToList())
        {
            Reminders.Remove(id);
        }

        return Task.CompletedTask;
    }

    public Task ClearAsync(CancellationToken cancellationToken)
    {
        Reminders.Clear();
        return Task.CompletedTask;
    }
}

/// <summary>The waiting changes in memory, in the order they were added.</summary>
internal sealed class MemoryPendingChanges : IPendingChanges
{
    public List<PendingChange> Changes { get; } = [];

    public Task AddAsync(PendingChange change, CancellationToken cancellationToken)
    {
        Changes.Add(change);
        return Task.CompletedTask;
    }

    public Task<IReadOnlyList<PendingChange>> GetAsync(CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<PendingChange>>([.. Changes]);

    public Task CompleteAsync(Guid id, CancellationToken cancellationToken)
    {
        Changes.RemoveAll(c => c.Id == id);
        return Task.CompletedTask;
    }

    public Task DiscardForOfferAsync(Guid offerId, CancellationToken cancellationToken)
    {
        Changes.RemoveAll(c => c.OfferId == offerId);
        return Task.CompletedTask;
    }

    public Task ClearAsync(CancellationToken cancellationToken)
    {
        Changes.Clear();
        return Task.CompletedTask;
    }
}

/// <summary>
/// The API for the view model tests. Its change feed sends every offer it has (and the offers it sent before
/// and no longer has, as deleted), whatever the token: simple, and what a first sync gets.
/// </summary>
internal sealed class FakeOfferClient : IOfferClient, ISyncFeed
{
    private readonly HashSet<Guid> _sent = [];

    public List<Stage> Stages { get; } = [.. OfferData.Stages];

    public Dictionary<Guid, OfferDetail> Offers { get; } = [];

    /// <summary>Thrown by every call when set.</summary>
    public Exception? Failure { get; set; }

    /// <summary>Thrown by the next stage change when set.</summary>
    public Exception? StageFailure { get; set; }

    public Exception? CreateFailure { get; set; }

    public DuplicateCheck Duplicates { get; set; } = DuplicateCheck.None;

    /// <summary>Holds the answer for an offer's details until completed (a slow request).</summary>
    public Dictionary<Guid, TaskCompletionSource> DetailGates { get; } = [];

    /// <summary>Holds the offer list until completed (a slow refresh).</summary>
    public TaskCompletionSource? ListGate { get; set; }

    /// <summary>Holds the next stage change until completed.</summary>
    public TaskCompletionSource? StageGate { get; set; }

    /// <summary>Thrown by the duplicate check when set.</summary>
    public Exception? DuplicateFailure { get; set; }

    /// <summary>Thrown by the change feed when set.</summary>
    public Exception? FeedFailure { get; set; }

    public List<string> Calls { get; } = [];

    public Task<IReadOnlyList<Stage>> GetStagesAsync(CancellationToken cancellationToken) =>
        Run<IReadOnlyList<Stage>>("stages", () => [.. Stages]);

    public async Task<IReadOnlyList<OfferSummary>> GetOffersAsync(CancellationToken cancellationToken)
    {
        Calls.Add("list");
        return Failure is { } failure ? throw failure : [.. Offers.Values.Select(o => o.Summary)];
    }

    public async Task<ChangesPage> GetChangesAsync(string? since, CancellationToken cancellationToken)
    {
        Calls.Add("offers");
        if (ListGate is { } gate)
        {
            await gate.Task;
        }

        if ((Failure ?? FeedFailure) is { } failure)
        {
            throw failure;
        }

        var deleted = _sent.Where(id => !Offers.ContainsKey(id)).Select(id => new RemoteOffer(id, null)).ToList();
        _sent.ExceptWith(deleted.Select(d => d.Id));
        _sent.UnionWith(Offers.Keys);
        return new ChangesPage([.. Offers.Values.Select(o => new RemoteOffer(o.Summary.Id, o)), .. deleted], "token", HasMore: false);
    }

    public async Task<OfferDetail> GetOfferAsync(Guid id, CancellationToken cancellationToken)
    {
        Calls.Add($"offer:{id}");
        if (DetailGates.TryGetValue(id, out var gate))
        {
            await gate.Task;
        }

        if (Failure is { } failure)
        {
            throw failure;
        }

        return Offers.TryGetValue(id, out var offer) ? offer : throw new OfferNotFoundException();
    }

    public async Task<OfferDetail> ChangeStageAsync(Guid id, StageId stage, string eTag, CancellationToken cancellationToken)
    {
        if (StageGate is { } gate)
        {
            await gate.Task;
        }

        return await Run($"stage:{id}:{stage}:{eTag}", () =>
        {
            if (StageFailure is { } failure)
            {
                StageFailure = null;
                throw failure;
            }

            var updated = Offers[id] with { Summary = Offers[id].Summary with { Stage = stage }, ETag = "\"v2\"" };
            Offers[id] = updated;
            return updated;
        });
    }

    public Task<OfferDetail> CreateAsync(NewOffer offer, Guid idempotencyKey, CancellationToken cancellationToken) =>
        Run($"create:{idempotencyKey}:{offer.Id}", () =>
        {
            if (CreateFailure is { } failure)
            {
                throw failure;
            }

            var summary = OfferData.Summary(offer.Title, offer.Company, offer.Stage) with { SourceUrl = offer.Url, WorkMode = offer.WorkMode };
            var created = OfferData.Detail(offer.Id is { } id ? summary with { Id = id } : summary);
            Offers[created.Summary.Id] = created;
            return created;
        });

    /// <summary>Thrown by the next request to set an offer's CV when set.</summary>
    public Exception? CvFailure { get; set; }

    /// <summary>Thrown by the requests for a CV's PDF when set.</summary>
    public Exception? CvPdfFailure { get; set; }

    public Task<OfferDetail> SetCvAsync(Guid id, OfferCv? cv, string eTag, CancellationToken cancellationToken) =>
        Run($"cv:{id}:{cv?.CvId}:{cv?.VersionNo}:{eTag}", () =>
        {
            if (CvFailure is { } failure)
            {
                CvFailure = null;
                throw failure;
            }

            var updated = Offers[id] with { CvLabel = cv?.Label, ETag = "\"v2\"" };
            Offers[id] = updated;
            return updated;
        });

    public Task AddCvPdfAsync(Guid id, CancellationToken cancellationToken) =>
        Run($"cvPdf:{id}", () => CvPdfFailure is { } failure ? throw failure : true);

    public Task<OfferDetail> AppendNoteAsync(Guid id, string note, Guid idempotencyKey, CancellationToken cancellationToken) =>
        Run($"note:{id}:{idempotencyKey}", () =>
        {
            var updated = Offers[id] with { Notes = OfferSync.WithNote(Offers[id].Notes, note), ETag = "\"v2\"" };
            Offers[id] = updated;
            return updated;
        });

    public Task<Reminder> CreateReminderAsync(Reminder reminder, Guid idempotencyKey, CancellationToken cancellationToken) =>
        Run($"reminder:{reminder.Id}", () => reminder);

    public Task<Reminder> CompleteReminderAsync(Guid reminderId, Guid idempotencyKey, CancellationToken cancellationToken) =>
        Run<Reminder>($"done:{reminderId}", () => throw new OfferNotFoundException());

    public Task<DuplicateCheck> FindDuplicatesAsync(string? url, string? company, string? title, CancellationToken cancellationToken) =>
        Run($"duplicates:{url}|{company}|{title}", () => DuplicateFailure is { } failure ? throw failure : Duplicates);

    private Task<T> Run<T>(string call, Func<T> answer)
    {
        Calls.Add(call);
        return Failure is { } failure ? Task.FromException<T>(failure) : Task.FromResult(answer());
    }
}

internal static class TestSync
{
    /// <summary>The sync engine on the fakes (the fake client is also the change feed).</summary>
    public static OfferSync Create(
        IOfferStore store,
        IPendingChanges queue,
        FakeOfferClient client,
        INetworkStatus network,
        ISettingsStore? settings = null,
        TimeProvider? time = null) =>
        new(store, queue, client, client, settings ?? new MemorySettingsStore(), network, time ?? TimeProvider.System);

    /// <summary>The main CVs on the fakes.</summary>
    public static Jmac.Desktop.Core.Cvs.MainCvs MainCvs(FakeCvClient? client = null, FakeCvPdfs? pdfs = null) =>
        new(client ?? new FakeCvClient(), pdfs ?? new FakeCvPdfs());

    /// <summary>The account's local data on the fakes (clearing it goes through the sync engine).</summary>
    public static LocalAccountData Accounts(IOfferStore store, IPendingChanges queue, ISettingsStore settings) =>
        new(new OfferSync(store, queue, new FakeOfferClient(), new FakeOfferClient(), settings, new FakeNetwork(), TimeProvider.System), queue, settings);
}

/// <summary>The user's CVs on the server.</summary>
internal sealed class FakeCvClient : Jmac.Desktop.Core.Cvs.ICvClient
{
    public List<Jmac.Desktop.Core.Cvs.CvSummary> Cvs { get; } = [];

    public Dictionary<Guid, List<Jmac.Desktop.Core.Cvs.CvVersion>> Versions { get; } = [];

    public Exception? Failure { get; set; }

    public List<string> Calls { get; } = [];

    public Task<IReadOnlyList<Jmac.Desktop.Core.Cvs.CvSummary>> GetCvsAsync(CancellationToken cancellationToken) =>
        Run<IReadOnlyList<Jmac.Desktop.Core.Cvs.CvSummary>>("cvs", () => [.. Cvs]);

    public Task<Jmac.Desktop.Core.Cvs.CvDocument> GetCvAsync(Guid cvId, CancellationToken cancellationToken) =>
        Run<Jmac.Desktop.Core.Cvs.CvDocument>("cv:" + cvId, () => throw new NotSupportedException("The view models never read a CV's content."));

    public Task<IReadOnlyList<Jmac.Desktop.Core.Cvs.CvVersion>> GetVersionsAsync(Guid cvId, CancellationToken cancellationToken) =>
        Run<IReadOnlyList<Jmac.Desktop.Core.Cvs.CvVersion>>($"versions:{cvId}", () => [.. Versions.GetValueOrDefault(cvId) ?? []]);

    public Task SetMainAsync(string language, Guid cvId, CancellationToken cancellationToken) =>
        Run($"main:{language}:{cvId}", () =>
        {
            for (var i = 0; i < Cvs.Count; i++)
            {
                if (Cvs[i].Language == language)
                {
                    Cvs[i] = Cvs[i] with { IsMain = Cvs[i].Id == cvId };
                }
            }

            return true;
        });

    public Task DownloadPdfAsync(Guid cvId, int versionNo, string target, CancellationToken cancellationToken) =>
        Run($"pdf:{cvId}:{versionNo}", () =>
        {
            File.WriteAllText(target, $"%PDF {cvId} {versionNo}");
            return true;
        });

    private Task<T> Run<T>(string call, Func<T> answer)
    {
        Calls.Add(call);
        return Failure is { } failure ? Task.FromException<T>(failure) : Task.FromResult(answer());
    }
}

/// <summary>PDFs of CV versions in a temporary folder.</summary>
internal sealed class FakeCvPdfs : Jmac.Desktop.Core.Cvs.ICvPdfs
{
    public string Folder { get; } = Path.Combine(Path.GetTempPath(), $"jmac-cv-pdf-{Guid.NewGuid():N}");

    public Exception? Failure { get; set; }

    public int Cleared { get; private set; }

    public Task ClearAsync(CancellationToken cancellationToken)
    {
        Cleared++;
        return Task.CompletedTask;
    }

    public Task<string> GetAsync(Guid cvId, Jmac.Desktop.Core.Cvs.CvVersion version, CancellationToken cancellationToken)
    {
        if (Failure is { } failure)
        {
            return Task.FromException<string>(failure);
        }

        Directory.CreateDirectory(Folder);
        var path = Path.Combine(Folder, $"{version.Id:N}.pdf");
        File.WriteAllText(path, $"%PDF {cvId} {version.VersionNo}");
        return Task.FromResult(path);
    }
}

/// <summary>Stages and offers as the API sends them.</summary>
internal static class OfferData
{
    public static readonly Stage[] Stages =
    [
        new(StageId.Saved, "Zapisana", "Saved", "#64748b", 20, false, false),
        new(StageId.Applied, "Złożona", "Applied", "#2563eb", 30, false, false),
        new(StageId.TechnicalInterview, "Rozmowa techniczna", "Technical interview", "#c026d3", 60, true, false),
        new(StageId.Rejected, "Odrzucona", "Rejected", "#dc2626", 0, false, true),
    ];

    public static OfferSummary Summary(string title, string company, StageId stage = StageId.Applied, DateTimeOffset? applied = null, string? location = null) =>
        new(Guid.CreateVersion7(), title, company, location, WorkMode.Remote, OfferSource.Manual, null, stage, applied ?? DateTimeOffset.Parse("2026-11-01T10:00:00Z", CultureInfo.InvariantCulture),
            null, null, null, null, null, null, DateTimeOffset.Parse("2026-10-01T10:00:00Z", CultureInfo.InvariantCulture), DateTimeOffset.Parse("2026-11-02T10:00:00Z", CultureInfo.InvariantCulture));

    public static OfferDetail Detail(OfferSummary summary) => new(summary, null, null, "Opis", null, null, null, "\"v1\"");
}

internal sealed class FakeUsers : IUserClient
{
    public CurrentUser User { get; set; } = new(Guid.NewGuid(), "ada@example.com", "Ada Lovelace", "pl", 60);

    public Exception? Failure { get; set; }

    public Task<CurrentUser> GetCurrentUserAsync(CancellationToken cancellationToken) =>
        Failure is { } failure ? Task.FromException<CurrentUser>(failure) : Task.FromResult(User);

    public List<OwnerProfile> SavedOwners { get; } = [];

    public Exception? SaveFailure { get; set; }

    public Task UpdateOwnerAsync(OwnerProfile profile, CancellationToken cancellationToken)
    {
        if (SaveFailure is { } failure)
        {
            return Task.FromException(failure);
        }

        SavedOwners.Add(profile);
        return Task.CompletedTask;
    }
}

internal sealed class FakeLocalApi : Jmac.Desktop.Core.Local.ILocalApi
{
    public bool Enabled { get; set; } = true;

    public string LogPath => "C:/data/server/logs/api.log";

    public int Port { get; set; } = Jmac.Desktop.Core.Local.LocalPortSettings.DefaultPort;

    public Uri BaseAddress => new($"http://127.0.0.1:{Port}/");

    public Queue<Jmac.Desktop.Core.Local.LocalApiStart> Results { get; } = new();

    public Jmac.Desktop.Core.Local.LocalApiStart? NextPortChangeResult { get; set; }

    public int Starts { get; private set; }

    public List<int> PortChanges { get; } = [];

    public Task<Jmac.Desktop.Core.Local.LocalApiStart> StartAsync(CancellationToken cancellationToken)
    {
        Starts++;
        return Task.FromResult(Results.Count > 0 ? Results.Dequeue() : new Jmac.Desktop.Core.Local.LocalApiStart(true));
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    public Task<Jmac.Desktop.Core.Local.LocalApiStart> ChangePortAsync(int port, CancellationToken cancellationToken)
    {
        PortChanges.Add(port);
        if (NextPortChangeResult is { Ready: false } failed)
        {
            return Task.FromResult(failed);
        }

        Port = port;
        return Task.FromResult(new Jmac.Desktop.Core.Local.LocalApiStart(true));
    }
}

internal sealed class FakeNetwork : INetworkStatus
{
    public bool IsOnline { get; set; } = true;
}

internal sealed class FakeThemes : IThemeApplier
{
    public List<AppTheme> Applied { get; } = [];

    public void Apply(AppTheme theme) => Applied.Add(theme);
}

internal sealed class MemorySettingsStore : ISettingsStore
{
    public Dictionary<string, string> Values { get; } = [];

    public Task<string?> GetAsync(string key, CancellationToken cancellationToken) =>
        Task.FromResult(Values.TryGetValue(key, out var value) ? value : null);

    public Task SetAsync(string key, string? value, CancellationToken cancellationToken)
    {
        if (value is null)
        {
            Values.Remove(key);
        }
        else
        {
            Values[key] = value;
        }

        return Task.CompletedTask;
    }
}

/// <summary>Runs a test body in a culture (texts and number/date formats) and restores the previous one.</summary>
internal sealed class UiCulture : IDisposable
{
    private readonly CultureInfo _previousUi = CultureInfo.CurrentUICulture;
    private readonly CultureInfo _previous = CultureInfo.CurrentCulture;

    public UiCulture(string name)
    {
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(name);
        CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo(name);
    }

    public void Dispose()
    {
        CultureInfo.CurrentUICulture = _previousUi;
        CultureInfo.CurrentCulture = _previous;
    }
}
