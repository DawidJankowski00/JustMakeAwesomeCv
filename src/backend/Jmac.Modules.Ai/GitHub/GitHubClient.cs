using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Jmac.SharedKernel.Results;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Jmac.Modules.Ai.GitHub;

/// <summary>The <c>GitHub</c> configuration section.</summary>
public sealed class GitHubOptions
{
    public const string SectionName = "GitHub";

    /// <summary>Replaces GitHub's address in the Testing environment only (a local fake); ignored everywhere else.</summary>
    public string? TestAddress { get; set; }
}

/// <summary>A public repository as GitHub lists it. Every text is written by others: data, never instructions.</summary>
public sealed record GitHubRepository(
    string Account,
    string Name,
    string? Description,
    string? Language,
    IReadOnlyList<string> Topics,
    int Stars,
    bool IsFork,
    bool IsArchived,
    DateTimeOffset? CreatedAt,
    DateTimeOffset? PushedAt)
{
    /// <summary>Made from the checked names, never taken from the answer.</summary>
    public string Url => $"https://github.com/{Account}/{Name}";
}

/// <summary>A repository with what its description can be made from.</summary>
public sealed record GitHubSnapshot(GitHubRepository Repository, IReadOnlyList<string> Languages, string? Readme, bool ReadmeTruncated);

public sealed record GitHubRepositoryList(string Account, IReadOnlyList<GitHubRepository> Repositories, bool Truncated);

/// <summary>GitHub's rules for names; anything else never becomes part of an address.</summary>
internal static partial class GitHubNames
{
    public static bool IsAccount(string? value) => value is not null && Account().IsMatch(value);

    public static bool IsRepository(string? value) => value is not null and not "." and not ".." && Repository().IsMatch(value);

    /// <summary>The "account/name" of a link to a repository on github.com, lower case; null for any other link.</summary>
    public static string? FromLink(string? link)
    {
        if (string.IsNullOrWhiteSpace(link))
        {
            return null;
        }

        var match = Link().Match(link.Trim());
        if (!match.Success)
        {
            return null;
        }

        var name = match.Groups["name"].Value;
        name = name.EndsWith(".git", StringComparison.OrdinalIgnoreCase) ? name[..^4] : name;
        return IsAccount(match.Groups["account"].Value) && IsRepository(name) ? $"{match.Groups["account"].Value}/{name}".ToLowerInvariant() : null;
    }

    [GeneratedRegex("^[A-Za-z0-9](?:[A-Za-z0-9]|-(?=[A-Za-z0-9])){0,38}\\z")]
    private static partial Regex Account();

    [GeneratedRegex("^[A-Za-z0-9._-]{1,100}\\z")]
    private static partial Regex Repository();

    [GeneratedRegex("^(?:https?://)?(?:www\\.)?github\\.com/(?<account>[^/?#]+)/(?<name>[^/?#]+?)/?(?:[?#].*)?\\z", RegexOptions.IgnoreCase)]
    private static partial Regex Link();
}

/// <summary>
/// Reads public repositories from GitHub's API, without a token and only when the user asks. It can reach exactly one
/// address, <see cref="Address"/>: names are checked before they become part of it, redirects are not followed, and a handler
/// refuses any other host. Answers are limited in size and kept for a short time, because without a token GitHub allows 60
/// requests an hour; once that limit is reached nothing is sent until GitHub's reset time.
/// </summary>
internal sealed partial class GitHubClient : IDisposable
{
    public static readonly Uri Address = new("https://api.github.com/");

    public static readonly TimeSpan CacheTime = TimeSpan.FromMinutes(10);

    public const int PageSize = 100;

    /// <summary>300 repositories: more than one person picks projects from.</summary>
    public const int MaxPages = 3;

    public const int MaxAnswerBytes = 3 * 1024 * 1024;

    public const int MaxReadmeBytes = 200 * 1024;

    /// <summary>What is kept of a README: the beginning says what a project is.</summary>
    public const int MaxReadmeLength = 20_000;

    private const int MaxCached = 200;

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower };

    private readonly Uri _address;
    private readonly HttpClient _http;
    private readonly TimeProvider _time;
    private readonly ILogger<GitHubClient> _logger;
    private readonly Lock _lock = new();
    private readonly Dictionary<string, (DateTimeOffset Until, object Value)> _cache = new(StringComparer.Ordinal);
    private DateTimeOffset? _limitedUntil;

    public GitHubClient(IOptions<GitHubOptions> options, IHostEnvironment environment, TimeProvider time, ILogger<GitHubClient> logger)
    {
        ArgumentNullException.ThrowIfNull(options);
        _address = AddressFor(options.Value, environment);
        _time = time;
        _logger = logger;

        // Outside the HTTP client factory on purpose: its default handler would repeat a refused request against the limit.
        _http = new HttpClient(new OnlyAddressHandler(_address)
        {
            InnerHandler = new SocketsHttpHandler
            {
                AllowAutoRedirect = false,
                UseCookies = false,
                AutomaticDecompression = DecompressionMethods.All,
                PooledConnectionLifetime = TimeSpan.FromMinutes(5),
            },
        })
        {
            BaseAddress = _address,
            Timeout = TimeSpan.FromSeconds(20),
        };
        _http.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("JustMakeAwsomeCv", null));
        _http.DefaultRequestHeaders.Add("X-GitHub-Api-Version", "2022-11-28");
    }

    /// <summary>GitHub's address; in the Testing environment the configured fake.</summary>
    internal static Uri AddressFor(GitHubOptions options, IHostEnvironment environment) =>
        environment.IsEnvironment("Testing") && !string.IsNullOrWhiteSpace(options.TestAddress) ? new Uri(options.TestAddress) : Address;

    public void Dispose() => _http.Dispose();

    /// <summary>The public repositories an account owns, the last changed first.</summary>
    public async Task<Result<GitHubRepositoryList>> ListAsync(string account, CancellationToken cancellationToken)
    {
        if (!GitHubNames.IsAccount(account))
        {
            return AccountInvalid;
        }

        var key = $"list:{account.ToLowerInvariant()}";
        if (Cached<GitHubRepositoryList>(key) is { } cached)
        {
            return cached;
        }

        var repositories = new List<GitHubRepository>();
        var truncated = false;
        for (var page = 1; page <= MaxPages; page++)
        {
            var path = string.Create(CultureInfo.InvariantCulture, $"users/{account}/repos?per_page={PageSize}&type=owner&sort=pushed&page={page}");
            var answer = await ReadAsync<List<RepositoryDto?>>(path, AccountNotFound, cancellationToken);
            if (!answer.IsSuccess)
            {
                return answer.Error;
            }

            repositories.AddRange(answer.Value.Select(ToRepository).OfType<GitHubRepository>());
            truncated = answer.Value.Count >= PageSize;
            if (!truncated)
            {
                break;
            }
        }

        return Keep(key, new GitHubRepositoryList(account, repositories, truncated));
    }

    /// <summary>A repository with its languages and README.</summary>
    public async Task<Result<GitHubSnapshot>> GetAsync(string account, string name, CancellationToken cancellationToken)
    {
        if (!GitHubNames.IsAccount(account))
        {
            return AccountInvalid;
        }

        if (!GitHubNames.IsRepository(name))
        {
            return RepositoryNotFound;
        }

        var key = $"repository:{account}/{name}".ToLowerInvariant();
        if (Cached<GitHubSnapshot>(key) is { } cached)
        {
            return cached;
        }

        // The list the user picked it from has most of it: one request of the hourly limit less.
        var listed = Cached<GitHubRepositoryList>($"list:{account.ToLowerInvariant()}")?.Repositories
            .FirstOrDefault(r => string.Equals(r.Name, name, StringComparison.OrdinalIgnoreCase));
        if (listed is null)
        {
            var answer = await ReadAsync<RepositoryDto>($"repos/{account}/{name}", RepositoryNotFound, cancellationToken);
            if (!answer.IsSuccess)
            {
                return answer.Error;
            }

            listed = ToRepository(answer.Value);
            if (listed is null)
            {
                return RepositoryNotFound;
            }
        }

        var languages = await ReadAsync<Dictionary<string, long>>($"repos/{listed.Account}/{listed.Name}/languages", RepositoryNotFound, cancellationToken);
        if (!languages.IsSuccess)
        {
            return languages.Error;
        }

        var readme = await ReadmeAsync(listed, cancellationToken);
        if (!readme.IsSuccess)
        {
            return readme.Error;
        }

        return Keep(key, new GitHubSnapshot(
            listed,
            [.. languages.Value.OrderByDescending(l => l.Value).Select(l => Line(l.Key, 60)).OfType<string>().Take(30)],
            readme.Value.Text,
            readme.Value.Truncated));
    }

    private static Error AccountInvalid => Error.Validation("github_account_invalid", "This is not a GitHub account name.");

    private static Error AccountNotFound => Error.NotFound("github_account_not_found", "GitHub has no such account.");

    private static Error RepositoryNotFound => Error.NotFound("github_repository_not_found", "GitHub has no such public repository.");

    private static Error Unavailable => Error.Unavailable("github_unavailable", "GitHub cannot be reached right now; try again later.");

    /// <summary>The README as text; none is not an error.</summary>
    private async Task<Result<(string? Text, bool Truncated)>> ReadmeAsync(GitHubRepository repository, CancellationToken cancellationToken)
    {
        var answer = await SendAsync(
            $"repos/{repository.Account}/{repository.Name}/readme",
            "application/vnd.github.raw+json",
            notFound: null,
            async (stream, token) =>
            {
                var (bytes, truncated) = await ReadBytesAsync(stream, MaxReadmeBytes, token);
                var text = Text(Encoding.UTF8.GetString(bytes));
                return ((string?)(text.Length <= MaxReadmeLength ? text : text[..MaxReadmeLength]), truncated || text.Length > MaxReadmeLength);
            },
            cancellationToken);
        if (!answer.IsSuccess)
        {
            return answer.Error;
        }

        var (readme, truncated) = answer.Value;
        return (string.IsNullOrWhiteSpace(readme) ? null : readme, truncated);
    }

    private Task<Result<T>> ReadAsync<T>(string path, Error notFound, CancellationToken cancellationToken)
        where T : class =>
        SendAsync(
            path,
            "application/vnd.github+json",
            notFound,
            async (stream, token) =>
            {
                var (bytes, truncated) = await ReadBytesAsync(stream, MaxAnswerBytes, token);
                return truncated ? throw new JsonException("The answer is too large.") : JsonSerializer.Deserialize<T>(bytes, Json) ?? throw new JsonException("An empty answer.");
            },
            cancellationToken);

    /// <param name="path">The path below the address, made of checked names only.</param>
    /// <param name="accept">The media type asked for.</param>
    /// <param name="notFound">The error for a 404; null: an empty result.</param>
    /// <param name="read">Reads the body of a successful answer.</param>
    /// <param name="cancellationToken">Stops the request.</param>
    private async Task<Result<T>> SendAsync<T>(
        string path, string accept, Error? notFound, Func<Stream, CancellationToken, Task<T>> read, CancellationToken cancellationToken)
    {
        if (Limit() is { } limited)
        {
            return limited;
        }

        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, path);
            request.Headers.Accept.ParseAdd(accept);
            using var response = await _http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
            if (response.IsSuccessStatusCode)
            {
                await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
                return await read(stream, cancellationToken);
            }

            if (IsLimited(response))
            {
                return Limited(response);
            }

            // A redirect means that the account or repository moved: it is not followed to another address.
            if (response.StatusCode == HttpStatusCode.NotFound || (int)response.StatusCode is >= 300 and < 400)
            {
                return notFound is null ? await read(Stream.Null, cancellationToken) : notFound;
            }

            LogRefused((int)response.StatusCode);
            return Unavailable;
        }
        catch (Exception failure) when (failure is HttpRequestException or JsonException or IOException
            || (failure is TaskCanceledException && !cancellationToken.IsCancellationRequested))
        {
            LogFailed(failure.GetType().Name);
            return Unavailable;
        }
    }

    private static bool IsLimited(HttpResponseMessage response) =>
        response.StatusCode is HttpStatusCode.TooManyRequests
        || (response.StatusCode is HttpStatusCode.Forbidden
            && (response.Headers.RetryAfter is not null || Header(response, "x-ratelimit-remaining") == "0"));

    private Error Limited(HttpResponseMessage response)
    {
        var now = _time.GetUtcNow();
        var until = now + TimeSpan.FromMinutes(1);
        if (response.Headers.RetryAfter?.Delta is { } delay)
        {
            until = now + delay;
        }
        else if (long.TryParse(Header(response, "x-ratelimit-reset"), NumberStyles.None, CultureInfo.InvariantCulture, out var reset) && reset is > 0 and < 100_000_000_000)
        {
            until = DateTimeOffset.FromUnixTimeSeconds(reset);
        }

        // Never longer than GitHub's own window, whatever the answer says.
        var latest = now + TimeSpan.FromHours(1);
        until = until > latest ? latest : until;
        lock (_lock)
        {
            _limitedUntil = until;
        }

        return LimitedUntil(until, now);
    }

    private Error? Limit()
    {
        var now = _time.GetUtcNow();
        lock (_lock)
        {
            return _limitedUntil is { } until && until > now ? LimitedUntil(until, now) : null;
        }
    }

    private static Error LimitedUntil(DateTimeOffset until, DateTimeOffset now) => new(
        "github_rate_limited",
        "GitHub's hourly limit is used up; it resets at the time in availableAt.",
        ErrorType.TooManyRequests,
        new Dictionary<string, object?>
        {
            [Error.RetryAfterDetail] = (int)Math.Ceiling(Math.Max(1, (until - now).TotalSeconds)),
            ["availableAt"] = until,
        });

    private static string? Header(HttpResponseMessage response, string name) =>
        response.Headers.TryGetValues(name, out var values) ? values.FirstOrDefault() : null;

    private static async Task<(byte[] Bytes, bool Truncated)> ReadBytesAsync(Stream stream, int max, CancellationToken cancellationToken)
    {
        using var kept = new MemoryStream();
        var buffer = new byte[16 * 1024];
        int read;
        while ((read = await stream.ReadAsync(buffer, cancellationToken)) > 0)
        {
            var room = max - (int)kept.Length;
            if (read > room)
            {
                await kept.WriteAsync(buffer.AsMemory(0, room), cancellationToken);
                return (kept.ToArray(), true);
            }

            await kept.WriteAsync(buffer.AsMemory(0, read), cancellationToken);
        }

        return (kept.ToArray(), false);
    }

    private static GitHubRepository? ToRepository(RepositoryDto? dto) =>
        dto is { Private: not true } && GitHubNames.IsAccount(dto.Owner?.Login) && GitHubNames.IsRepository(dto.Name)
            ? new GitHubRepository(
                dto.Owner!.Login!,
                dto.Name!,
                Line(dto.Description, 500),
                Line(dto.Language, 60),
                [.. (dto.Topics ?? []).Select(topic => Line(topic, 60)).OfType<string>().Take(20)],
                Math.Max(0, dto.StargazersCount ?? 0),
                dto.Fork ?? false,
                dto.Archived ?? false,
                dto.CreatedAt,
                dto.PushedAt)
            : null;

    private static string? Line(string? value, int max)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        var line = new string(value.Select(c => char.IsControl(c) ? ' ' : c).ToArray()).Trim();
        return line.Length <= max ? line : line[..max].TrimEnd();
    }

    private static string Text(string value) => new(value.Where(c => c is '\n' or '\t' || !char.IsControl(c)).ToArray());

    private T? Cached<T>(string key)
        where T : class
    {
        lock (_lock)
        {
            return _cache.TryGetValue(key, out var entry) && entry.Until > _time.GetUtcNow() ? entry.Value as T : null;
        }
    }

    private T Keep<T>(string key, T value)
        where T : class
    {
        var now = _time.GetUtcNow();
        lock (_lock)
        {
            foreach (var old in _cache.Where(entry => entry.Value.Until <= now).Select(entry => entry.Key).ToList())
            {
                _cache.Remove(old);
            }

            if (_cache.Count >= MaxCached)
            {
                _cache.Remove(_cache.MinBy(entry => entry.Value.Until).Key);
            }

            _cache[key] = (now + CacheTime, value);
        }

        return value;
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "GitHub answered {Status}.")]
    private partial void LogRefused(int status);

    [LoggerMessage(Level = LogLevel.Warning, Message = "GitHub could not be read: {Failure}.")]
    private partial void LogFailed(string failure);

    private sealed record OwnerDto(string? Login);

    private sealed record RepositoryDto(
        string? Name, OwnerDto? Owner, bool? Private, string? Description, string? Language, IReadOnlyList<string>? Topics,
        int? StargazersCount, bool? Fork, bool? Archived, DateTimeOffset? CreatedAt, DateTimeOffset? PushedAt);

    /// <summary>Refuses a request to any other address (a mistake in a path can never leave GitHub's API).</summary>
    internal sealed class OnlyAddressHandler(Uri allowed) : DelegatingHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            ArgumentNullException.ThrowIfNull(request);
            return request.RequestUri is { } address && address.Scheme == allowed.Scheme && address.Host == allowed.Host && address.Port == allowed.Port
                && address.UserInfo.Length == 0
                ? base.SendAsync(request, cancellationToken)
                : Task.FromException<HttpResponseMessage>(new HttpRequestException("Only GitHub's API address may be reached."));
        }
    }
}
