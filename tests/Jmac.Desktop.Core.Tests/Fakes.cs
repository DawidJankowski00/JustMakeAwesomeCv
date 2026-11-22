using System.Globalization;
using Jmac.Desktop.Core.Accounts;
using Jmac.Desktop.Core.Offers;
using Jmac.Desktop.Core.Platform;
using Jmac.Desktop.Core.Settings;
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
}

internal sealed class MemoryOfferStore : IOfferStore
{
    public List<Stage> Stages { get; } = [];

    public Dictionary<Guid, OfferDetail> Offers { get; } = [];

    public Task<IReadOnlyList<Stage>> GetStagesAsync(CancellationToken cancellationToken) => Task.FromResult<IReadOnlyList<Stage>>([.. Stages]);

    public Task<IReadOnlyList<OfferSummary>> GetOffersAsync(CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<OfferSummary>>([.. Offers.Values.Select(o => o.Summary)]);

    public Task<OfferDetail?> GetOfferAsync(Guid id, CancellationToken cancellationToken) =>
        Task.FromResult(Offers.TryGetValue(id, out var offer) ? offer with { ETag = null } : null);

    public Task ReplaceAllAsync(IReadOnlyList<Stage> stages, IReadOnlyList<OfferSummary> offers, CancellationToken cancellationToken)
    {
        Stages.Clear();
        Stages.AddRange(stages);
        var keep = offers.ToDictionary(o => o.Id);
        foreach (var id in Offers.Keys.Where(id => !keep.ContainsKey(id)).ToList())
        {
            Offers.Remove(id);
        }

        foreach (var offer in offers)
        {
            Offers[offer.Id] = Offers.TryGetValue(offer.Id, out var known) ? known with { Summary = offer } : OfferData.Detail(offer);
        }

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

internal sealed class FakeOfferClient : IOfferClient
{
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

    public List<string> Calls { get; } = [];

    public Task<IReadOnlyList<Stage>> GetStagesAsync(CancellationToken cancellationToken) =>
        Run<IReadOnlyList<Stage>>("stages", () => [.. Stages]);

    public async Task<IReadOnlyList<OfferSummary>> GetOffersAsync(CancellationToken cancellationToken)
    {
        Calls.Add("offers");
        if (ListGate is { } gate)
        {
            await gate.Task;
        }

        return Failure is { } failure ? throw failure : [.. Offers.Values.Select(o => o.Summary)];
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
        Run($"create:{idempotencyKey}", () =>
        {
            if (CreateFailure is { } failure)
            {
                throw failure;
            }

            var created = OfferData.Detail(OfferData.Summary(offer.Title, offer.Company, offer.Stage) with { SourceUrl = offer.Url, WorkMode = offer.WorkMode });
            Offers[created.Summary.Id] = created;
            return created;
        });

    public Task<DuplicateCheck> FindDuplicatesAsync(string? url, string? company, string? title, CancellationToken cancellationToken) =>
        Run($"duplicates:{url}|{company}|{title}", () => DuplicateFailure is { } failure ? throw failure : Duplicates);

    private Task<T> Run<T>(string call, Func<T> answer)
    {
        Calls.Add(call);
        return Failure is { } failure ? Task.FromException<T>(failure) : Task.FromResult(answer());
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
