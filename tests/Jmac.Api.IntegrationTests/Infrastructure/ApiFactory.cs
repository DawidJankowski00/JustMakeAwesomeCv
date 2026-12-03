using System.Collections.Concurrent;
using System.Net.Http.Headers;
using Jmac.Infrastructure.Persistence;
using Jmac.Modules.Cv.Features;
using Jmac.SharedKernel.Results;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;

namespace Jmac.Api.IntegrationTests.Infrastructure;

/// <summary>
/// Hosts the real API against a real SQLite database file and local file store in a temporary folder.
/// Only the external boundaries are replaced: the database file, local storage root, fake PDF renderer
/// (overridden in <see cref="InstalledBrowserPdfTests"/>), Gemini fake and token issuer.
/// </summary>
public sealed class ApiFactory : WebApplicationFactory<Program>, IAsyncLifetime
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "jmac-tests", Guid.NewGuid().ToString("N"));
    private readonly string? _liveGeminiKey;

    /// <summary>The API with the Gemini fake (every test in this project).</summary>
    public ApiFactory()
    {
    }

    /// <summary>
    /// The API against the real Gemini API with this key, the configured models and their free-tier limits
    /// (the AI evaluation run). Requests wait for a free per-minute slot instead of answering "busy".
    /// </summary>
    /// <remarks>Internal: xUnit needs a fixture to have one public constructor.</remarks>
    internal ApiFactory(string liveGeminiKey) => _liveGeminiKey = liveGeminiKey;

    /// <summary>The Gemini API as the API's real Google client sees it in tests.</summary>
    public GeminiFake Gemini { get; } = new();

    /// <summary>GitHub's API as the API's real client sees it in tests.</summary>
    public GitHubFake GitHub { get; } = new();

    /// <summary>Controllable fake PDF renderer for CV endpoint tests.</summary>
    public FakePdfRenderer PdfRenderer { get; } = new();

    /// <summary>The API's database file (tests read and change it directly where they must).</summary>
    public string DatabaseConnectionString => new SqliteConnectionStringBuilder { DataSource = Path.Combine(_folder, "jmac.db") }.ConnectionString;

    public async ValueTask InitializeAsync()
    {
        Directory.CreateDirectory(_folder);
        await Services.GetRequiredService<DatabaseInitializer>().InitializeAsync(CancellationToken.None);
    }

    public override async ValueTask DisposeAsync()
    {
        await base.DisposeAsync();
        Gemini.Dispose();
        GitHub.Dispose();
        SqliteConnection.ClearAllPools();
        try
        {
            Directory.Delete(_folder, recursive: true);
        }
        catch (IOException)
        {
            // A file still open by a late reader stays in the temp folder.
        }
    }

    /// <summary>Creates a client that authenticates as the user with the given token subject.</summary>
    public HttpClient CreateClientFor(string subject, string? name = null, string? email = null)
    {
        var client = CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue(
            "Bearer", TestTokens.For(subject, name, email));
        return client;
    }

    /// <summary>Creates a client for a brand-new user.</summary>
    public HttpClient CreateClientForNewUser() => CreateClientFor($"test-{Guid.NewGuid():N}");

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Testing");
        builder.UseSetting("ConnectionStrings:jmacdb", DatabaseConnectionString);
        builder.UseSetting("Auth:Audience", TestTokens.Audience);
        builder.UseSetting("Storage:RootPath", Path.Combine(_folder, "files"));
        builder.UseSetting("GitHub:TestAddress", GitHub.Url);

        if (_liveGeminiKey is not null)
        {
            builder.UseSetting("Ai:Gemini:ApiKey", _liveGeminiKey);
            builder.UseSetting("Ai:Extraction:Provider", "Gemini");
            builder.UseSetting("Ai:Tailoring:Provider", "Gemini");
            builder.UseSetting("Ai:Extraction:MaxWaitSeconds", "90");
            builder.UseSetting("Ai:Tailoring:MaxWaitSeconds", "90");
            builder.UseSetting("Ai:Projects:Provider", "Gemini");
            builder.UseSetting("Ai:Projects:MaxWaitSeconds", "90");
            builder.UseSetting("Ai:Translation:Provider", "Gemini");
            builder.UseSetting("Ai:Translation:MaxWaitSeconds", "90");
            builder.UseSetting("Ai:Documents:Provider", "Gemini");
            builder.UseSetting("Ai:Documents:MaxWaitSeconds", "90");
        }
        else
        {
            UseGeminiFake(builder);
        }

        builder.ConfigureServices(services =>
        {
            services.AddSingleton<IPdfRenderer>(PdfRenderer);
            services.PostConfigure<JwtBearerOptions>(JwtBearerDefaults.AuthenticationScheme, options =>
            {
                options.Authority = null;
                options.Configuration = new OpenIdConnectConfiguration { Issuer = TestTokens.Issuer };
                options.TokenValidationParameters.IssuerSigningKey = TestTokens.SigningKey;
                options.TokenValidationParameters.ValidIssuer = TestTokens.Issuer;
                options.TokenValidationParameters.ValidAudience = TestTokens.Audience;
            });
        });
    }

    /// <summary>AI: the real Gemini provider against the local fake, with limits the tests do not reach by chance.</summary>
    private void UseGeminiFake(IWebHostBuilder builder)
    {
        builder.UseSetting("Ai:Gemini:ApiKey", GeminiFake.ApiKey);
        builder.UseSetting("Ai:Gemini:BaseUrl", Gemini.Url);
        builder.UseSetting("Ai:Extraction:Provider", "Gemini");
        builder.UseSetting("Ai:Extraction:Model", GeminiFake.Model);
        builder.UseSetting("Ai:Extraction:RequestsPerMinute", "1000");
        builder.UseSetting("Ai:Extraction:TokensPerMinute", "100000000");
        builder.UseSetting("Ai:Extraction:RequestsPerDay", "100000");
        builder.UseSetting("Ai:Extraction:MaxWaitSeconds", "10");
        builder.UseSetting("Ai:Tailoring:Provider", "Gemini");
        builder.UseSetting("Ai:Tailoring:Model", GeminiFake.TailoringModel);
        builder.UseSetting("Ai:Tailoring:RequestsPerMinute", "1000");
        builder.UseSetting("Ai:Tailoring:TokensPerMinute", "100000000");
        builder.UseSetting("Ai:Tailoring:RequestsPerDay", "100000");
        builder.UseSetting("Ai:Tailoring:MaxWaitSeconds", "10");
        builder.UseSetting("Ai:Projects:Provider", "Gemini");
        builder.UseSetting("Ai:Projects:Model", GeminiFake.ProjectsModel);
        builder.UseSetting("Ai:Projects:RequestsPerMinute", "1000");
        builder.UseSetting("Ai:Projects:TokensPerMinute", "100000000");
        builder.UseSetting("Ai:Projects:RequestsPerDay", "100000");
        builder.UseSetting("Ai:Projects:MaxWaitSeconds", "10");
        builder.UseSetting("Ai:Translation:Provider", "Gemini");
        builder.UseSetting("Ai:Translation:Model", GeminiFake.TranslationModel);
        builder.UseSetting("Ai:Translation:RequestsPerMinute", "1000");
        builder.UseSetting("Ai:Translation:TokensPerMinute", "100000000");
        builder.UseSetting("Ai:Translation:RequestsPerDay", "100000");
        builder.UseSetting("Ai:Translation:MaxWaitSeconds", "10");
        builder.UseSetting("Ai:Documents:Provider", "Gemini");
        builder.UseSetting("Ai:Documents:Model", GeminiFake.DocumentsModel);
        builder.UseSetting("Ai:Documents:RequestsPerMinute", "1000");
        builder.UseSetting("Ai:Documents:TokensPerMinute", "100000000");
        builder.UseSetting("Ai:Documents:RequestsPerDay", "100000");
        builder.UseSetting("Ai:Documents:MaxWaitSeconds", "10");
    }
}

/// <summary>In-memory programmable <see cref="IPdfRenderer"/> for endpoint tests.</summary>
public sealed class FakePdfRenderer : IPdfRenderer
{
    private readonly ConcurrentDictionary<string, Func<string, CancellationToken, Task<Result<byte[]>>>> _handlers = new(StringComparer.Ordinal);
    private readonly ConcurrentQueue<string> _calls = new();

    public IReadOnlyCollection<string> Calls => [.. _calls];

    public void Register(string marker, Func<string, CancellationToken, Task<Result<byte[]>>> handler) =>
        _handlers[marker] = handler;

    public async Task<Result<byte[]>> RenderAsync(string content, CancellationToken cancellationToken)
    {
        _calls.Enqueue(content);
        foreach (var (marker, handler) in _handlers)
        {
            if (content.Contains(marker, StringComparison.Ordinal))
            {
                return await handler(content, cancellationToken);
            }
        }

        return Error.Unavailable("pdf_unavailable", "No fake PDF handler registered for this test marker.", TimeSpan.FromSeconds(30));
    }
}
