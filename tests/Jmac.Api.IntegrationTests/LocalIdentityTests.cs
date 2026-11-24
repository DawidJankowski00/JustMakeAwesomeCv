using System.Net;
using System.Net.Http.Headers;
using System.Security.Claims;
using System.Security.Cryptography;
using Jmac.Api.Auth;
using Jmac.Api.IntegrationTests.Infrastructure;
using Jmac.Api.Local;
using Jmac.Modules.Identity.Features;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;

namespace Jmac.Api.IntegrationTests;

public sealed class LocalIdentityTests(ApiFactory factory) : IDisposable
{
    private const string LocalTokenUri = "/api/v1/local/token";
    private const string DevTokenUri = "/api/v1/dev/token";

    private readonly List<string> _tempDirs = [];

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public void Dispose()
    {
        foreach (var dir in _tempDirs)
        {
            if (Directory.Exists(dir))
            {
                try
                {
                    Directory.Delete(dir, recursive: true);
                }
                catch (IOException)
                {
                    // Best-effort cleanup of temp test folders.
                }
            }
        }
    }

    [Fact]
    public async Task Local_token_endpoint_is_not_available_outside_local_environment()
    {
        var response = await factory.CreateClient().PostJsonAsync(LocalTokenUri, new LocalTokenRequest("anything"));

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task Development_endpoint_is_absent_in_local_environment()
    {
        var dataDir = CreateTempDataDir();
        using var local = CreateLocalHost(dataDir);

        var response = await local.CreateClient().PostJsonAsync(DevTokenUri, new DevTokenRequest("dev@example.com", "Dev"));

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task First_start_creates_protected_keys_and_exchanges_secret_for_12h_owner_token()
    {
        var dataDir = CreateTempDataDir();
        using var local = CreateLocalHost(dataDir);
        using var client = local.CreateClient();

        var serverDir = Path.Combine(dataDir, "server");
        var clientKeyPath = Path.Combine(serverDir, "local-client.key");
        var signingKeyPath = Path.Combine(serverDir, "token-signing.key");
        var keysDir = Path.Combine(serverDir, "keys");

        Assert.True(File.Exists(clientKeyPath));
        Assert.True(File.Exists(signingKeyPath));
        Assert.True(Directory.Exists(keysDir));
        Assert.NotEmpty(Directory.GetFiles(keysDir, "key-*.xml"));

        var storedBytes = await File.ReadAllBytesAsync(clientKeyPath, Ct);
        var secretBytes = LocalClientSecretStore.UnprotectBytes(storedBytes);
        Assert.Equal(LocalClientSecretStore.SecretByteLength, secretBytes.Length);
        if (OperatingSystem.IsWindows())
        {
            // DPAPI CurrentUser wraps the raw 32 bytes in a protected blob.
            Assert.NotEqual(secretBytes, storedBytes);
        }

        var response = await client.PostJsonAsync(LocalTokenUri, new LocalTokenRequest(Convert.ToBase64String(secretBytes)));
        response.EnsureSuccessStatusCode();
        var token = await response.ReadJsonAsync<LocalTokenResponse>();

        Assert.True(token.ExpiresAt > DateTimeOffset.UtcNow.AddHours(11));
        Assert.True(token.ExpiresAt <= DateTimeOffset.UtcNow.AddHours(12).AddMinutes(1));

        var parsed = new JsonWebTokenHandler().ReadJsonWebToken(token.AccessToken);
        Assert.Equal(LocalTokenIssuer.Issuer, parsed.Issuer);
        Assert.Equal(LocalTokenIssuer.OwnerSubject, parsed.Subject);

        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token.AccessToken);
        var me = await client.GetJsonAsync<MeResponse>("/api/v1/me");
        Assert.Equal(LocalIdentityInitializer.DefaultOwnerName(), me.DisplayName);
    }

    [Fact]
    public async Task Token_still_works_after_api_restart()
    {
        var dataDir = CreateTempDataDir();
        string accessToken;

        using (var firstHost = CreateLocalHost(dataDir))
        {
            using var firstClient = firstHost.CreateClient();
            var secret = ReadSecretBase64(dataDir);
            var tokenResponse = await firstClient.PostJsonAsync(LocalTokenUri, new LocalTokenRequest(secret));
            tokenResponse.EnsureSuccessStatusCode();
            accessToken = (await tokenResponse.ReadJsonAsync<LocalTokenResponse>()).AccessToken;
        }

        using var restartedHost = CreateLocalHost(dataDir);
        using var restartedClient = restartedHost.CreateClient();
        restartedClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);

        var meResponse = await restartedClient.GetAsync(new Uri("/api/v1/me", UriKind.Relative), Ct);

        Assert.Equal(HttpStatusCode.OK, meResponse.StatusCode);
        var me = await meResponse.ReadJsonAsync<MeResponse>();
        Assert.Equal(LocalIdentityInitializer.DefaultOwnerName(), me.DisplayName);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("not-base64!!!")]
    [InlineData("AAAA")]
    public async Task Wrong_or_malformed_secret_is_refused_with_401(string candidate)
    {
        var dataDir = CreateTempDataDir();
        using var local = CreateLocalHost(dataDir);
        using var client = local.CreateClient();

        var response = await client.PostJsonAsync(LocalTokenUri, new LocalTokenRequest(candidate));

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Equal("invalid_local_secret", (await response.ReadProblemAsync()).Code);
    }

    [Fact]
    public async Task Secret_with_one_flipped_bit_is_refused_with_401()
    {
        var dataDir = CreateTempDataDir();
        using var local = CreateLocalHost(dataDir);
        using var client = local.CreateClient();

        var secretBytes = LocalClientSecretStore.UnprotectBytes(await File.ReadAllBytesAsync(Path.Combine(dataDir, "server", "local-client.key"), Ct));
        secretBytes[0] ^= 0x01;

        var response = await client.PostJsonAsync(LocalTokenUri, new LocalTokenRequest(Convert.ToBase64String(secretBytes)));

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Equal("invalid_local_secret", (await response.ReadProblemAsync()).Code);
    }

    [Fact]
    public async Task Token_signed_by_another_key_is_refused()
    {
        var dataDirA = CreateTempDataDir();
        var dataDirB = CreateTempDataDir();

        using var hostA = CreateLocalHost(dataDirA);
        using var hostB = CreateLocalHost(dataDirB);

        using var clientA = hostA.CreateClient();
        var tokenResponse = await clientA.PostJsonAsync(LocalTokenUri, new LocalTokenRequest(ReadSecretBase64(dataDirA)));
        tokenResponse.EnsureSuccessStatusCode();
        var tokenFromA = (await tokenResponse.ReadJsonAsync<LocalTokenResponse>()).AccessToken;

        // Positive control: host B accepts a token issued by itself.
        using var clientB = hostB.CreateClient();
        var tokenResponseB = await clientB.PostJsonAsync(LocalTokenUri, new LocalTokenRequest(ReadSecretBase64(dataDirB)));
        tokenResponseB.EnsureSuccessStatusCode();
        var tokenFromB = (await tokenResponseB.ReadJsonAsync<LocalTokenResponse>()).AccessToken;
        clientB.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", tokenFromB);
        Assert.Equal(HttpStatusCode.OK, (await clientB.GetAsync(new Uri("/api/v1/me", UriKind.Relative), Ct)).StatusCode);

        // 1. Token from another local installation (different signing key) must be rejected.
        clientB.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", tokenFromA);
        Assert.Equal(HttpStatusCode.Unauthorized, (await clientB.GetAsync(new Uri("/api/v1/me", UriKind.Relative), Ct)).StatusCode);

        // 2. Forged token with the exact issuer, audience and subject but a random signing key must be rejected.
        var forgedKey = new SymmetricSecurityKey(RandomNumberGenerator.GetBytes(32));
        var forgedDescriptor = new SecurityTokenDescriptor
        {
            Issuer = LocalTokenIssuer.Issuer,
            Audience = LocalTokenIssuer.DefaultAudience,
            Subject = new ClaimsIdentity([new Claim("sub", LocalTokenIssuer.OwnerSubject), new Claim("oid", LocalTokenIssuer.OwnerSubject)]),
            IssuedAt = DateTime.UtcNow,
            NotBefore = DateTime.UtcNow,
            Expires = DateTime.UtcNow.AddHours(1),
            SigningCredentials = new SigningCredentials(forgedKey, SecurityAlgorithms.HmacSha256),
        };
        var forgedToken = new JsonWebTokenHandler().CreateToken(forgedDescriptor);
        clientB.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", forgedToken);
        Assert.Equal(HttpStatusCode.Unauthorized, (await clientB.GetAsync(new Uri("/api/v1/me", UriKind.Relative), Ct)).StatusCode);
    }

    [Fact]
    public async Task Expired_token_is_refused_with_401()
    {
        var dataDir = CreateTempDataDir();
        using var local = CreateLocalHost(dataDir);
        using var client = local.CreateClient();
        var issuer = local.Services.GetRequiredService<LocalTokenIssuer>();

        var past = DateTime.UtcNow.AddHours(-1);
        var expiredDescriptor = new SecurityTokenDescriptor
        {
            Issuer = LocalTokenIssuer.Issuer,
            Audience = issuer.Audience,
            Subject = new ClaimsIdentity([new Claim("sub", LocalTokenIssuer.OwnerSubject), new Claim("oid", LocalTokenIssuer.OwnerSubject)]),
            IssuedAt = past.AddHours(-12),
            NotBefore = past.AddHours(-12),
            Expires = past,
            SigningCredentials = new SigningCredentials(issuer.SigningKey, SecurityAlgorithms.HmacSha256),
        };
        var expiredToken = new JsonWebTokenHandler().CreateToken(expiredDescriptor);

        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", expiredToken);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync(new Uri("/api/v1/me", UriKind.Relative), Ct)).StatusCode);
    }

    [Fact]
    public async Task Corrupted_client_key_is_moved_aside_and_regenerated_on_start()
    {
        var dataDir = CreateTempDataDir();
        var serverDir = Path.Combine(dataDir, "server");
        var clientKeyPath = Path.Combine(serverDir, "local-client.key");
        string oldSecret;

        using (var firstHost = CreateLocalHost(dataDir))
        {
            using var firstClient = firstHost.CreateClient();
            oldSecret = ReadSecretBase64(dataDir);
        }

        // Corrupt server/local-client.key (simulates backup restored on another Windows profile).
        await File.WriteAllBytesAsync(clientKeyPath, [0xDE, 0xAD, 0xBE, 0xEF, 0x01, 0x02], Ct);

        using var restartedHost = CreateLocalHost(dataDir);
        using var restartedClient = restartedHost.CreateClient();

        Assert.NotEmpty(Directory.GetFiles(serverDir, "local-client.key.unreadable-*"));
        Assert.Equal(HttpStatusCode.Unauthorized, (await restartedClient.PostJsonAsync(LocalTokenUri, new LocalTokenRequest(oldSecret))).StatusCode);

        var newSecret = ReadSecretBase64(dataDir);
        Assert.NotEqual(oldSecret, newSecret);
        var tokenResponse = await restartedClient.PostJsonAsync(LocalTokenUri, new LocalTokenRequest(newSecret));
        tokenResponse.EnsureSuccessStatusCode();
        var token = (await tokenResponse.ReadJsonAsync<LocalTokenResponse>()).AccessToken;

        restartedClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        Assert.Equal(HttpStatusCode.OK, (await restartedClient.GetAsync(new Uri("/api/v1/me", UriKind.Relative), Ct)).StatusCode);
    }

    [Fact]
    public async Task Corrupted_token_signing_key_is_moved_aside_and_regenerated_on_start()
    {
        var dataDir = CreateTempDataDir();
        var serverDir = Path.Combine(dataDir, "server");
        var signingKeyPath = Path.Combine(serverDir, "token-signing.key");
        string oldToken;

        using (var firstHost = CreateLocalHost(dataDir))
        {
            using var firstClient = firstHost.CreateClient();
            var tokenResp = await firstClient.PostJsonAsync(LocalTokenUri, new LocalTokenRequest(ReadSecretBase64(dataDir)));
            tokenResp.EnsureSuccessStatusCode();
            oldToken = (await tokenResp.ReadJsonAsync<LocalTokenResponse>()).AccessToken;
        }

        await File.WriteAllBytesAsync(signingKeyPath, [0xBA, 0xAD, 0xF0, 0x0D, 0x99], Ct);

        using var restartedHost = CreateLocalHost(dataDir);
        using var restartedClient = restartedHost.CreateClient();

        Assert.NotEmpty(Directory.GetFiles(serverDir, "token-signing.key.unreadable-*"));

        // Old token signed with the previous key must be rejected.
        restartedClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", oldToken);
        Assert.Equal(HttpStatusCode.Unauthorized, (await restartedClient.GetAsync(new Uri("/api/v1/me", UriKind.Relative), Ct)).StatusCode);

        // Exchanging the client secret issues a new token that works.
        var newTokenResp = await restartedClient.PostJsonAsync(LocalTokenUri, new LocalTokenRequest(ReadSecretBase64(dataDir)));
        newTokenResp.EnsureSuccessStatusCode();
        var newToken = (await newTokenResp.ReadJsonAsync<LocalTokenResponse>()).AccessToken;
        restartedClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", newToken);
        Assert.Equal(HttpStatusCode.OK, (await restartedClient.GetAsync(new Uri("/api/v1/me", UriKind.Relative), Ct)).StatusCode);
    }

    [Fact]
    public async Task Missing_data_protection_key_ring_regenerates_signing_key_on_start()
    {
        var dataDir = CreateTempDataDir();
        var serverDir = Path.Combine(dataDir, "server");
        var keysDir = Path.Combine(serverDir, "keys");
        string oldToken;

        using (var firstHost = CreateLocalHost(dataDir))
        {
            using var firstClient = firstHost.CreateClient();
            var tokenResp = await firstClient.PostJsonAsync(LocalTokenUri, new LocalTokenRequest(ReadSecretBase64(dataDir)));
            tokenResp.EnsureSuccessStatusCode();
            oldToken = (await tokenResp.ReadJsonAsync<LocalTokenResponse>()).AccessToken;
        }

        // Delete all Data Protection key ring files while leaving token-signing.key intact.
        foreach (var xml in Directory.GetFiles(keysDir, "*.xml"))
        {
            File.Delete(xml);
        }

        using var restartedHost = CreateLocalHost(dataDir);
        using var restartedClient = restartedHost.CreateClient();

        Assert.NotEmpty(Directory.GetFiles(keysDir, "key-*.xml"));
        Assert.NotEmpty(Directory.GetFiles(serverDir, "token-signing.key.unreadable-*"));

        restartedClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", oldToken);
        Assert.Equal(HttpStatusCode.Unauthorized, (await restartedClient.GetAsync(new Uri("/api/v1/me", UriKind.Relative), Ct)).StatusCode);

        var newTokenResp = await restartedClient.PostJsonAsync(LocalTokenUri, new LocalTokenRequest(ReadSecretBase64(dataDir)));
        newTokenResp.EnsureSuccessStatusCode();
        var newToken = (await newTokenResp.ReadJsonAsync<LocalTokenResponse>()).AccessToken;
        restartedClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", newToken);
        Assert.Equal(HttpStatusCode.OK, (await restartedClient.GetAsync(new Uri("/api/v1/me", UriKind.Relative), Ct)).StatusCode);
    }

    [Fact]
    public async Task Owner_is_created_once_across_two_parallel_first_starts()
    {
        await DeleteLocalOwnerAsync();
        var dataDir = CreateTempDataDir();

        using var host1 = CreateLocalHost(dataDir);
        using var host2 = CreateLocalHost(dataDir);

        // CreateClient triggers host startup (including LocalIdentityInitializer) on both hosts concurrently.
        var start1 = Task.Run(() => host1.CreateClient(), Ct);
        var start2 = Task.Run(() => host2.CreateClient(), Ct);
        var clients = await Task.WhenAll(start1, start2);

        try
        {
            Assert.Equal(1, await CountLocalOwnersAsync());

            // Both instances converged on the same client secret and signing key.
            var secret = ReadSecretBase64(dataDir);
            var tokenResponse = await clients[0].PostJsonAsync(LocalTokenUri, new LocalTokenRequest(secret));
            tokenResponse.EnsureSuccessStatusCode();
            var token = (await tokenResponse.ReadJsonAsync<LocalTokenResponse>()).AccessToken;

            clients[1].DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
            var me = await clients[1].GetJsonAsync<MeResponse>("/api/v1/me");
            Assert.Equal(LocalIdentityInitializer.DefaultOwnerName(), me.DisplayName);
        }
        finally
        {
            foreach (var client in clients)
            {
                client.Dispose();
            }
        }
    }

    private string CreateTempDataDir()
    {
        var dir = Path.Combine(Path.GetTempPath(), $"jmac-local-test-{Guid.NewGuid():N}");
        Directory.CreateDirectory(dir);
        _tempDirs.Add(dir);
        return dir;
    }

    private static string ReadSecretBase64(string dataDir)
    {
        var raw = LocalClientSecretStore.UnprotectBytes(File.ReadAllBytes(Path.Combine(dataDir, "server", "local-client.key")));
        return Convert.ToBase64String(raw);
    }

    private LocalApiFactory CreateLocalHost(string dataDir) => new(factory, dataDir);

    private async Task DeleteLocalOwnerAsync()
    {
        await using var connection = new SqlConnection(factory.AdminConnectionString);
        await connection.OpenAsync(Ct);
        await using var command = connection.CreateCommand();
        command.CommandText = "DELETE FROM users.Users WHERE ExternalSubjectId = @sub";
        command.Parameters.AddWithValue("@sub", LocalTokenIssuer.OwnerSubject);
        await command.ExecuteNonQueryAsync(Ct);
    }

    private async Task<int> CountLocalOwnersAsync()
    {
        await using var connection = new SqlConnection(factory.AdminConnectionString);
        await connection.OpenAsync(Ct);
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT COUNT(*) FROM users.Users WHERE ExternalSubjectId = @sub";
        command.Parameters.AddWithValue("@sub", LocalTokenIssuer.OwnerSubject);
        return Convert.ToInt32(await command.ExecuteScalarAsync(Ct), System.Globalization.CultureInfo.InvariantCulture);
    }

    /// <summary>
    /// Boots the real API in the <c>Local</c> environment without any Entra or test-token overrides,
    /// sharing only the container database and storage already migrated by <see cref="ApiFactory"/>.
    /// </summary>
    private sealed class LocalApiFactory(ApiFactory shared, string dataDirectory) : WebApplicationFactory<Program>
    {
        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            builder.UseEnvironment(LocalEnvironment.EnvironmentName);
            builder.UseSetting("Local:DataDirectory", dataDirectory);
            builder.UseSetting("Database:MigrateOnStartup", "false");
            builder.UseSetting("ConnectionStrings:jmacdb", shared.AppConnectionString);
            builder.UseSetting("ConnectionStrings:jmacdb-migrations", shared.AdminConnectionString);
            builder.UseSetting("ConnectionStrings:blobs", shared.BlobsConnectionString);
            builder.UseSetting("PdfRenderer:BaseUrl", shared.PdfRenderer.Url);
        }
    }
}
