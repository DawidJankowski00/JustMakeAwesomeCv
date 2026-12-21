using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Net.Sockets;
using System.Reflection;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using Jmac.Api.Auth;
using Jmac.Api.IntegrationTests.Infrastructure;
using Jmac.Api.Local;
using Jmac.Desktop.Core.Accounts;
using Jmac.Desktop.Core.Mcp;
using Jmac.Desktop.Core.Users;
using Jmac.Desktop.Infrastructure;
using Jmac.Mcp.Tools;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Http;
using Microsoft.Extensions.Options;
using ModelContextProtocol;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;

namespace Jmac.Mcp.IntegrationTests;

/// <summary>
/// Verifies that the local MCP server syncs and writes using the local client secret
/// (<c>server/local-client.key</c> → <c>POST /api/v1/local/token</c>) with no Microsoft sign-in.
/// </summary>
public sealed class LocalTokenSyncTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    private static readonly string ServerDll = typeof(LocalTokenSyncTests).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
        .Single(attribute => attribute.Key == "ServerDll").Value!;

    private static readonly Account LocalOwner = new(null, "local|owner", SignInMethod.Local);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Process_level_write_tool_queues_change_and_syncs_to_real_local_api_without_microsoft_sign_in()
    {
        await using var data = await McpTestData.CreateAsync(Ct);
        await data.Services.GetRequiredService<LocalAccountData>().UseAsync(LocalOwner, Ct);
        await data.Services.GetRequiredService<McpSettings>().SetWritesAllowedAsync(true, Ct);

        await using var localApi = new KestrelLocalApiFactory(factory, data.DataDirectory);
        localApi.UseKestrel(0);
        localApi.StartServer();
        var apiBaseUrl = localApi.ClientOptions.BaseAddress;

        // Point connection.json at the real Kestrel local API.
        SharedConnection.From(apiBaseUrl).Save(data.DataDirectory);

        var uniqueTitle = $"Local MCP Offer {Guid.NewGuid():N}";
        await using var mcp = await McpClient.CreateAsync(
            new StdioClientTransport(new StdioClientTransportOptions
            {
                Name = "jmac-local-sync-test",
                Command = "dotnet",
                Arguments = [ServerDll, "--data-dir", data.DataDirectory],
            }),
            cancellationToken: Ct);

        var createResult = await mcp.CallToolAsync(
            "create_offer",
            new Dictionary<string, object?>
            {
                ["title"] = uniqueTitle,
                ["company"] = "Local Sync Corp",
                ["url"] = $"https://justjoin.it/job-offer/local-sync-{Guid.NewGuid():N}",
            },
            cancellationToken: Ct);
        Assert.False(createResult.IsError == true, ExtractText(createResult));

        // Authenticate directly against the real Kestrel local API using the local client secret and wait for sync.
        using var apiClient = new HttpClient { BaseAddress = apiBaseUrl };
        var secretBase64 = ReadLocalSecretBase64(data.DataDirectory);
        var tokenResponse = await apiClient.PostAsJsonAsync("/api/v1/local/token", new LocalTokenRequest(secretBase64), Ct);
        tokenResponse.EnsureSuccessStatusCode();
        var token = (await tokenResponse.Content.ReadFromJsonAsync<LocalTokenResponse>(Ct))!;
        apiClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token.AccessToken);

        var deadline = DateTimeOffset.UtcNow.AddSeconds(25);
        var synced = false;
        while (DateTimeOffset.UtcNow < deadline && !synced)
        {
            using var doc = JsonDocument.Parse(await apiClient.GetStringAsync(new Uri("/api/v1/offers", UriKind.Relative), Ct));
            synced = doc.RootElement.GetProperty("items").EnumerateArray()
                .Any(item => item.GetProperty("title").GetString() == uniqueTitle);
            if (!synced)
            {
                await Task.Delay(300, Ct);
            }
        }

        Assert.True(synced, $"Offer '{uniqueTitle}' queued by the MCP process did not sync to the local API within 25 s.");
    }

    [Fact]
    public async Task Process_level_profile_and_main_cv_tools_answer_with_every_property_their_schemas_require()
    {
        await using var data = await McpTestData.CreateAsync(Ct);
        await data.Services.GetRequiredService<LocalAccountData>().UseAsync(LocalOwner, Ct);
        await using var localApi = new KestrelLocalApiFactory(factory, data.DataDirectory);
        localApi.UseKestrel(0);
        localApi.StartServer();
        var apiBaseUrl = localApi.ClientOptions.BaseAddress;
        SharedConnection.From(apiBaseUrl).Save(data.DataDirectory);

        using var apiClient = new HttpClient { BaseAddress = apiBaseUrl };
        var tokenResponse = await apiClient.PostAsJsonAsync("/api/v1/local/token", new LocalTokenRequest(ReadLocalSecretBase64(data.DataDirectory)), Ct);
        tokenResponse.EnsureSuccessStatusCode();
        var token = (await tokenResponse.Content.ReadFromJsonAsync<LocalTokenResponse>(Ct))!;
        apiClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token.AccessToken);

        // Entries with nothing but what is required: the answers still carry their empty properties.
        async Task SaveAsync(string path, object body) => (await apiClient.PostAsJsonAsync(new Uri(path, UriKind.Relative), body, Ct)).EnsureSuccessStatusCode();
        (await apiClient.PutAsJsonAsync(new Uri("/api/v1/profile/skills", UriKind.Relative), new { skills = new[] { new { name = "C#" } } }, Ct)).EnsureSuccessStatusCode();
        await SaveAsync("/api/v1/profile/experiences", new { role = "Developer", company = "Contoso", sortOrder = 0, bullets = new[] { new { textEn = "Built an API" } } });
        await SaveAsync("/api/v1/profile/projects", new { name = "Tool", isPublic = false, sortOrder = 0, elements = Array.Empty<object>() });
        await SaveAsync("/api/v1/profile/certifications", new { name = "AZ-204", sortOrder = 0 });
        await SaveAsync("/api/v1/profile/educations", new { degree = "BSc", sortOrder = 0 });
        await SaveAsync("/api/v1/profile/languages", new { name = "English", sortOrder = 0 });
        await SaveAsync("/api/v1/cvs", new { name = "Main", isMaster = true, content = new { settings = new { template = "ats", lang = "en" }, summary = "Developer.", experience = Array.Empty<object>() } });

        await using var mcp = await McpClient.CreateAsync(
            new StdioClientTransport(new StdioClientTransportOptions
            {
                Name = "jmac-sections-test",
                Command = "dotnet",
                Arguments = [ServerDll, "--data-dir", data.DataDirectory],
            }),
            cancellationToken: Ct);
        var schemas = (await mcp.ListToolsAsync(cancellationToken: Ct)).ToDictionary(tool => tool.Name, tool => tool.ProtocolTool.OutputSchema!.Value);

        (string Tool, string? List)[] calls =
        [
            ("get_profile", null), ("get_skills", "skills"), ("get_experiences", "experiences"), ("get_projects", "projects"),
            ("get_certifications", "certifications"), ("get_educations", "educations"), ("get_languages", "languages"), ("get_main_cv", null),
        ];
        foreach (var (tool, list) in calls)
        {
            var arguments = tool == "get_main_cv" ? new Dictionary<string, object?> { ["language"] = "en" } : [];
            var result = await mcp.CallToolAsync(tool, arguments, cancellationToken: Ct);
            Assert.False(result.IsError == true, $"{tool}: {ExtractText(result)}");
            var answer = JsonNode.Parse(((JsonElement)result.StructuredContent!).GetRawText())!;
            var missing = OutputSchema.MissingRequired(schemas[tool], answer);
            Assert.True(missing.Count == 0, $"{tool}: required but missing: {string.Join(", ", missing)}");
            if (list is not null)
            {
                Assert.NotEmpty(answer[list]!.AsArray());
            }
        }

        var unknown = await mcp.CallToolAsync("get_main_cv", new Dictionary<string, object?> { ["language"] = "de" }, cancellationToken: Ct);
        Assert.True(unknown.IsError);
        Assert.Contains("must be pl or en", ExtractText(unknown), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Process_level_create_cv_saves_a_cv_that_list_cvs_shows_and_nothing_without_the_permission_or_with_an_unknown_id()
    {
        await using var data = await McpTestData.CreateAsync(Ct);
        await data.Services.GetRequiredService<LocalAccountData>().UseAsync(LocalOwner, Ct);
        await using var localApi = new KestrelLocalApiFactory(factory, data.DataDirectory);
        localApi.UseKestrel(0);
        localApi.StartServer();
        var apiBaseUrl = localApi.ClientOptions.BaseAddress;
        SharedConnection.From(apiBaseUrl).Save(data.DataDirectory);

        using var apiClient = new HttpClient { BaseAddress = apiBaseUrl };
        var tokenResponse = await apiClient.PostAsJsonAsync("/api/v1/local/token", new LocalTokenRequest(ReadLocalSecretBase64(data.DataDirectory)), Ct);
        tokenResponse.EnsureSuccessStatusCode();
        var token = (await tokenResponse.Content.ReadFromJsonAsync<LocalTokenResponse>(Ct))!;
        apiClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token.AccessToken);
        var company = $"Contoso {Guid.NewGuid():N}";
        (await apiClient.PostAsJsonAsync(
            new Uri("/api/v1/profile/experiences", UriKind.Relative),
            new { role = "Developer", company, sortOrder = 0, bullets = new[] { new { textEn = "Built an API" } } },
            Ct)).EnsureSuccessStatusCode();
        (await apiClient.PostAsJsonAsync(
            new Uri("/api/v1/cvs", UriKind.Relative),
            new { name = "Main", isMaster = true, content = new { settings = new { template = "ats", lang = "en" }, summary = "Developer.", experience = Array.Empty<object>() } },
            Ct)).EnsureSuccessStatusCode();

        await using var mcp = await McpClient.CreateAsync(
            new StdioClientTransport(new StdioClientTransportOptions
            {
                Name = "jmac-create-cv-test",
                Command = "dotnet",
                Arguments = [ServerDll, "--data-dir", data.DataDirectory],
            }),
            cancellationToken: Ct);

        async Task<JsonNode> AnswerAsync(string tool, Dictionary<string, object?> arguments)
        {
            var result = await mcp.CallToolAsync(tool, arguments, cancellationToken: Ct);
            Assert.False(result.IsError == true, $"{tool}: {ExtractText(result)}");
            return JsonNode.Parse(((JsonElement)result.StructuredContent!).GetRawText())!;
        }

        var position = (await AnswerAsync("get_experiences", []))["experiences"]!.AsArray().Single(e => e!["company"]!.GetValue<string>() == company)!;
        var before = (await AnswerAsync("list_cvs", []))["cvs"]!.AsArray().Count;
        Dictionary<string, object?> Arguments(string bulletId) => new()
        {
            ["summary"] = "A developer who builds services.",
            ["experiences"] = new[] { new { experienceId = position["id"]!.GetValue<string>(), bulletIds = new[] { bulletId } } },
            ["skillGroups"] = Array.Empty<object>(),
            ["language"] = "en",
        };
        var valid = Arguments(position["bullets"]![0]!["id"]!.GetValue<string>());

        // The user has not allowed changes (the default).
        var off = await mcp.CallToolAsync("create_cv", valid, cancellationToken: Ct);
        Assert.True(off.IsError);
        Assert.Contains("Changes by Claude are turned off", ExtractText(off), StringComparison.Ordinal);

        await data.Services.GetRequiredService<McpSettings>().SetWritesAllowedAsync(true, Ct);
        var unknown = Guid.NewGuid().ToString();
        var refused = await mcp.CallToolAsync("create_cv", Arguments(unknown), cancellationToken: Ct);
        Assert.True(refused.IsError);
        Assert.Contains(unknown, ExtractText(refused), StringComparison.Ordinal);
        Assert.Equal(before, (await AnswerAsync("list_cvs", []))["cvs"]!.AsArray().Count);

        var created = await AnswerAsync("create_cv", valid);
        var schema = (await mcp.ListToolsAsync(cancellationToken: Ct)).Single(tool => tool.Name == "create_cv").ProtocolTool.OutputSchema!.Value;
        Assert.Empty(OutputSchema.MissingRequired(schema, created));
        Assert.Equal("en", created["language"]!.GetValue<string>());
        var listed = (await AnswerAsync("list_cvs", []))["cvs"]!.AsArray();
        Assert.Equal(before + 1, listed.Count);
        Assert.Equal(created["name"]!.GetValue<string>(), listed.Single(cv => cv!["id"]!.GetValue<string>() == created["cvId"]!.GetValue<string>())!["name"]!.GetValue<string>());
    }

    [Fact]
    public async Task Process_level_a_cv_is_edited_and_undone_through_the_server_and_the_log_has_no_text_of_it()
    {
        await using var data = await McpTestData.CreateAsync(Ct);
        await data.Services.GetRequiredService<LocalAccountData>().UseAsync(LocalOwner, Ct);
        await using var localApi = new KestrelLocalApiFactory(factory, data.DataDirectory);
        localApi.UseKestrel(0);
        localApi.StartServer();
        var apiBaseUrl = localApi.ClientOptions.BaseAddress;
        SharedConnection.From(apiBaseUrl).Save(data.DataDirectory);
        using var apiClient = new HttpClient { BaseAddress = apiBaseUrl };
        var tokenResponse = await apiClient.PostAsJsonAsync("/api/v1/local/token", new LocalTokenRequest(ReadLocalSecretBase64(data.DataDirectory)), Ct);
        var token = (await tokenResponse.Content.ReadFromJsonAsync<LocalTokenResponse>(Ct))!;
        apiClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token.AccessToken);
        var name = $"Zażółć {Guid.NewGuid():N}";
        (await apiClient.PostAsJsonAsync(
            new Uri("/api/v1/cvs", UriKind.Relative),
            new { name, content = new { personal = new { fullName = "Ada", phone = "HIDDENOLD" }, summary = "SECRETTEXT one." } },
            Ct)).EnsureSuccessStatusCode();

        await using (var mcp = await McpClient.CreateAsync(
            new StdioClientTransport(new StdioClientTransportOptions
            {
                Name = "jmac-edit-cv-test",
                Command = "dotnet",
                Arguments = [ServerDll, "--data-dir", data.DataDirectory],
            }),
            cancellationToken: Ct))
        {
            var edit = new Dictionary<string, object?>
            {
                ["cv"] = name.Replace("Zażółć", "zazolc", StringComparison.Ordinal),
                ["edits"] = new object[]
                {
                    new { op = "replaceText", place = "summary", find = "one", value = "two" },
                    new { op = "set", place = "personal.phone", value = "HIDDENNEW" },
                },
            };
            var off = await mcp.CallToolAsync("edit_cv", edit, cancellationToken: Ct);
            Assert.True(off.IsError);
            Assert.Contains("Changes by Claude are turned off", ExtractText(off), StringComparison.Ordinal);

            await data.Services.GetRequiredService<McpSettings>().SetWritesAllowedAsync(true, Ct);
            var tools = await mcp.ListToolsAsync(cancellationToken: Ct);
            async Task<JsonNode> AnswerAsync(string tool, Dictionary<string, object?> arguments)
            {
                var result = await mcp.CallToolAsync(tool, arguments, cancellationToken: Ct);
                Assert.False(result.IsError == true, $"{tool}: {ExtractText(result)}");
                Assert.DoesNotContain("HIDDEN", ExtractText(result), StringComparison.Ordinal);
                var answer = JsonNode.Parse(((JsonElement)result.StructuredContent!).GetRawText())!;
                Assert.DoesNotContain("HIDDEN", answer.ToJsonString(), StringComparison.Ordinal);
                Assert.Empty(OutputSchema.MissingRequired(tools.Single(t => t.Name == tool).ProtocolTool.OutputSchema!.Value, answer));
                return answer;
            }

            var edited = await AnswerAsync("edit_cv", edit);
            Assert.Equal("SECRETTEXT two.", edited["changes"]![0]!["after"]!.GetValue<string>());
            Assert.True(edited["changes"]![1]!["hidden"]!.GetValue<bool>());
            Assert.Equal(new Uri(apiBaseUrl, $"editor/{edited["cv"]!["id"]!.GetValue<string>()}").AbsoluteUri, edited["address"]!.GetValue<string>());

            var undone = await AnswerAsync("undo_cv_change", new() { ["cv"] = name });
            Assert.Equal("SECRETTEXT one.", undone["changes"]!.AsArray().Single(c => c!["place"]!.GetValue<string>() == "summary")!["after"]!.GetValue<string>());
        }

        var calls = await data.Services.GetRequiredService<IMcpCallLog>().GetRecentAsync(10, Ct);
        Assert.Equal(["undo_cv_change", "edit_cv", "edit_cv"], calls.Select(c => c.Tool));
        Assert.Contains("replaceText summary, set personal.phone", calls[1].Arguments, StringComparison.Ordinal);
        Assert.All(calls, call =>
        {
            Assert.DoesNotContain("HIDDEN", call.Arguments + call.Error, StringComparison.Ordinal);
            Assert.DoesNotContain("SECRETTEXT", call.Arguments + call.Error, StringComparison.Ordinal);
        });
    }

    [Fact]
    public async Task Writes_are_still_refused_while_local_owner_is_unknown()
    {
        await using var data = await McpTestData.CreateAsync(Ct);
        await data.Services.GetRequiredService<LocalAccountData>().ForgetAsync(Ct);
        await data.Services.GetRequiredService<McpSettings>().SetWritesAllowedAsync(true, Ct);

        // Start a local API on the same data folder so server/local-client.key exists, but do NOT set account.owner.
        await using var localApi = new KestrelLocalApiFactory(factory, data.DataDirectory);
        _ = localApi.CreateClient();
        Assert.True(File.Exists(Path.Combine(data.DataDirectory, "server", "local-client.key")));

        var writes = data.Services.GetRequiredService<WriteTools>();
        var error = await Assert.ThrowsAsync<McpException>(() =>
            writes.CreateOfferAsync("Blocked Offer", "Acme", cancellationToken: Ct));

        Assert.Contains("Nobody is signed in", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Account_sync_uses_local_secret_without_microsoft_sign_in_and_handles_corrupted_secret()
    {
        var tempDir = Directory.CreateTempSubdirectory("jmac-mcp-local-auth-").FullName;
        try
        {
            await using var localApi = new KestrelLocalApiFactory(factory, tempDir);
            _ = localApi.CreateClient();

            await using var data = await McpTestData.CreateAsync(
                options =>
                {
                    options.DataDirectory = tempDir;
                    options.ApiBaseUrl = localApi.Server.BaseAddress;
                },
                services =>
                {
                    services.AddSingleton<IConfigureOptions<HttpClientFactoryOptions>>(new ApiServerHandlers(localApi.Server));
                },
                Ct);

            var auth = data.Services.GetRequiredService<IAuthService>();
            Assert.False(auth.Methods.Microsoft);
            Assert.True(auth.Methods.Local);

            await data.Services.GetRequiredService<LocalAccountData>().UseAsync(LocalOwner, Ct);
            var sync = data.Services.GetRequiredService<AccountSync>();
            Assert.Equal(AccountSyncState.Synced, await sync.RunOnceAsync(Ct));

            // Corrupt the client secret and clear cached token → next sync reports SignedOut.
            await auth.SignOutAsync(Ct);
            await File.WriteAllBytesAsync(Path.Combine(tempDir, "server", "local-client.key"), [0xDE, 0xAD, 0xBE, 0xEF], Ct);
            Assert.Equal(AccountSyncState.SignedOut, await sync.RunOnceAsync(Ct));
        }
        finally
        {
            if (Directory.Exists(tempDir))
            {
                try
                {
                    Directory.Delete(tempDir, recursive: true);
                }
                catch (IOException)
                {
                    // Best-effort cleanup.
                }
            }
        }
    }

    [Fact]
    public async Task Sync_recovers_automatically_after_local_api_rotates_signing_key()
    {
        var tempDir = Directory.CreateTempSubdirectory("jmac-mcp-local-rotate-").FullName;
        var port = FreePort();
        try
        {
            await using var firstApi = new KestrelLocalApiFactory(factory, tempDir);
            firstApi.UseKestrel(port);
            firstApi.StartServer();

            await using var data = await McpTestData.CreateAsync(
                options =>
                {
                    options.DataDirectory = tempDir;
                    options.ApiBaseUrl = firstApi.ClientOptions.BaseAddress;
                },
                null,
                Ct);

            await data.Services.GetRequiredService<LocalAccountData>().UseAsync(LocalOwner, Ct);
            var sync = data.Services.GetRequiredService<AccountSync>();
            var auth = data.Services.GetRequiredService<IAuthService>();

            Assert.Equal(AccountSyncState.Synced, await sync.RunOnceAsync(Ct));
            var oldToken = await auth.GetAccessTokenAsync(Ct);
            Assert.False(string.IsNullOrEmpty(oldToken));

            // Restart the local API on the same port with a rotated signing key (same data directory and client secret).
            await firstApi.DisposeAsync();
            var signingKeyPath = Path.Combine(tempDir, "server", "token-signing.key");
            Assert.True(File.Exists(signingKeyPath));
            File.Delete(signingKeyPath);

            await using var rotatedApi = new KestrelLocalApiFactory(factory, tempDir);
            rotatedApi.UseKestrel(port);
            rotatedApi.StartServer();

            // Positive control: the previously cached token is genuinely rejected by the restarted API.
            using (var probe = new HttpClient { BaseAddress = rotatedApi.ClientOptions.BaseAddress })
            {
                probe.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", oldToken);
                using var rejected = await probe.GetAsync(new Uri("/api/v1/me", UriKind.Relative), Ct);
                Assert.Equal(HttpStatusCode.Unauthorized, rejected.StatusCode);
            }

            // Without restarting the MCP services or signing out, sync and API calls recover automatically.
            Assert.Equal(AccountSyncState.Synced, await sync.RunOnceAsync(Ct));
            var refreshedToken = await auth.GetAccessTokenAsync(Ct);
            Assert.False(string.IsNullOrEmpty(refreshedToken));
            Assert.NotEqual(oldToken, refreshedToken);

            var currentUser = await data.Services.GetRequiredService<IUserClient>().GetCurrentUserAsync(Ct);
            Assert.NotEqual(Guid.Empty, currentUser.Id);
        }
        finally
        {
            if (Directory.Exists(tempDir))
            {
                try
                {
                    Directory.Delete(tempDir, recursive: true);
                }
                catch (IOException)
                {
                    // Best-effort cleanup.
                }
            }
        }
    }

    private static int FreePort()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        return ((IPEndPoint)listener.LocalEndpoint).Port;
    }

    private static string ReadLocalSecretBase64(string dataDirectory)
    {
        var stored = File.ReadAllBytes(Path.Combine(dataDirectory, "server", "local-client.key"));
        var raw = OperatingSystem.IsWindows()
            ? ProtectedData.Unprotect(stored, optionalEntropy: null, DataProtectionScope.CurrentUser)
            : stored;
        return Convert.ToBase64String(raw);
    }

    private static string ExtractText(CallToolResult result) =>
        string.Join('\n', result.Content.OfType<TextContentBlock>().Select(block => block.Text));

    private sealed class KestrelLocalApiFactory(ApiFactory shared, string dataDirectory) : WebApplicationFactory<Program>
    {
        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            builder.UseEnvironment(LocalEnvironment.EnvironmentName);
            builder.UseSetting("Local:DataDirectory", dataDirectory);
            builder.UseSetting("Database:MigrateOnStartup", "false");
            builder.UseSetting("ConnectionStrings:jmacdb", shared.DatabaseConnectionString);
        }
    }
}
