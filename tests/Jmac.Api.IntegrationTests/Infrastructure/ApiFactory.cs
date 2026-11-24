using System.Net.Http.Headers;
using Jmac.Infrastructure.Persistence;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;
using Testcontainers.Azurite;
using Testcontainers.MsSql;
using WireMock.Server;

namespace Jmac.Api.IntegrationTests.Infrastructure;

/// <summary>
/// Hosts the real API against SQL Server 2025 in a container. Only the boundaries are replaced: the
/// database connection and the token issuer. Like production, the API connects with a low-privilege
/// login (reader/writer, no db_owner), so row-level security is enforced; migrations run as the admin.
/// Tests isolate data by using a new user (token subject) per test.
/// </summary>
public sealed class ApiFactory : WebApplicationFactory<Program>, IAsyncLifetime
{
    private const string DatabaseName = "jmacdb";
    private const string AppLogin = "jmac_app";
    private static readonly string AppPassword = $"App-{Guid.NewGuid():N}!";

    /// <summary>Start-up attempts of the SQL Server container (see <see cref="StartSqlAsync"/>).</summary>
    private const int SqlStartAttempts = 3;

    private MsSqlContainer _sql = CreateSql();
    private readonly AzuriteContainer _azurite = new AzuriteBuilder("mcr.microsoft.com/azure-storage/azurite:latest").Build();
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

    /// <summary>The PDF renderer service (its own tests run it with real Chromium).</summary>
    public WireMockServer PdfRenderer { get; } = WireMockServer.Start();

    /// <summary>Connection as the database owner (migrations, test assertions that bypass RLS).</summary>
    public string AdminConnectionString { get; private set; } = string.Empty;

    /// <summary>Connection as the API's low-privilege login.</summary>
    public string AppConnectionString { get; private set; } = string.Empty;

    /// <summary>Connection string of the Azurite emulator.</summary>
    public string BlobsConnectionString => _azurite.GetConnectionString();

    public async ValueTask InitializeAsync()
    {
        await Task.WhenAll(StartSqlAsync(), _azurite.StartAsync());

        AdminConnectionString = new SqlConnectionStringBuilder(_sql.GetConnectionString()) { InitialCatalog = DatabaseName }.ConnectionString;
        AppConnectionString = new SqlConnectionStringBuilder(AdminConnectionString)
        {
            UserID = AppLogin,
            Password = AppPassword,
        }.ConnectionString;

        await CreateDatabaseAndAppLoginAsync();
        await Services.GetRequiredService<DatabaseInitializer>().InitializeAsync(CancellationToken.None);
    }

    public override async ValueTask DisposeAsync()
    {
        await base.DisposeAsync();
        await _sql.DisposeAsync();
        await _azurite.DisposeAsync();
        Gemini.Dispose();
        PdfRenderer.Dispose();
    }

    private static MsSqlContainer CreateSql() => new MsSqlBuilder("mcr.microsoft.com/mssql/server:2025-latest").Build();

    /// <summary>
    /// Starts SQL Server, with a fresh container when one exits while starting: on CI runners SQL Server
    /// occasionally crashes during start-up (a fatal error in its platform layer), which says nothing about
    /// the code under test. Only the start-up is retried, never a test.
    /// </summary>
    private async Task StartSqlAsync()
    {
        for (var attempt = 1; attempt < SqlStartAttempts; attempt++)
        {
            try
            {
                await _sql.StartAsync();
                return;
            }
            catch (DotNet.Testcontainers.Containers.ContainerNotRunningException)
            {
                await _sql.DisposeAsync();
                _sql = CreateSql();
            }
        }

        // The last attempt reports its failure.
        await _sql.StartAsync();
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
        builder.UseSetting("ConnectionStrings:jmacdb", AppConnectionString);
        builder.UseSetting($"ConnectionStrings:{DatabaseInitializer.MigrationConnectionName}", AdminConnectionString);
        builder.UseSetting("Auth:Audience", TestTokens.Audience);
        builder.UseSetting("ConnectionStrings:blobs", _azurite.GetConnectionString());
        builder.UseSetting("Storage:EnsureContainer", "true");
        builder.UseSetting("PdfRenderer:BaseUrl", PdfRenderer.Url);
        builder.UseSetting("PdfRenderer:TimeoutSeconds", "10");

        if (_liveGeminiKey is not null)
        {
            builder.UseSetting("Ai:Gemini:ApiKey", _liveGeminiKey);
            builder.UseSetting("Ai:Extraction:Provider", "Gemini");
            builder.UseSetting("Ai:Tailoring:Provider", "Gemini");
            builder.UseSetting("Ai:Extraction:MaxWaitSeconds", "90");
            builder.UseSetting("Ai:Tailoring:MaxWaitSeconds", "90");
        }
        else
        {
            UseGeminiFake(builder);
        }

        builder.ConfigureServices(services =>
            services.PostConfigure<JwtBearerOptions>(JwtBearerDefaults.AuthenticationScheme, options =>
            {
                options.Authority = null;
                options.Configuration = new OpenIdConnectConfiguration { Issuer = TestTokens.Issuer };
                options.TokenValidationParameters.IssuerSigningKey = TestTokens.SigningKey;
                options.TokenValidationParameters.ValidIssuer = TestTokens.Issuer;
                options.TokenValidationParameters.ValidAudience = TestTokens.Audience;
            }));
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
    }

    private async Task CreateDatabaseAndAppLoginAsync()
    {
        await using var connection = new SqlConnection(_sql.GetConnectionString());
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = $"""
            CREATE DATABASE [{DatabaseName}];
            CREATE LOGIN [{AppLogin}] WITH PASSWORD = '{AppPassword}', CHECK_POLICY = OFF;
            """;
        await command.ExecuteNonQueryAsync();

        command.CommandText = $"""
            USE [{DatabaseName}];
            CREATE USER [{AppLogin}] FOR LOGIN [{AppLogin}];
            ALTER ROLE db_datareader ADD MEMBER [{AppLogin}];
            ALTER ROLE db_datawriter ADD MEMBER [{AppLogin}];
            GRANT EXECUTE TO [{AppLogin}];
            """;
        await command.ExecuteNonQueryAsync();
    }
}
