using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Jmac.Api.Auth;
using Jmac.Api.IntegrationTests.Infrastructure;
using Jmac.Api.Local;
using Jmac.Modules.Cv.Features;
using Jmac.SharedKernel.Local;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Jmac.Api.IntegrationTests;

/// <summary>
/// Proves that booting <c>Jmac.Api</c> in the <c>Local</c> environment with only <c>Local:DataDirectory</c>
/// (and no <c>Storage:*</c> overrides) uses <c>LocalFileStorage</c> under <c>&lt;Local:DataDirectory&gt;/server/files</c>
/// and maps <c>/api/v1/storage/*</c> for both offer files and CV PDFs.
/// </summary>
public sealed class LocalStorageDefaultTests : IDisposable
{
    private readonly string _dataDir = Directory.CreateTempSubdirectory("jmac-local-storage-default-").FullName;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        try
        {
            Directory.Delete(_dataDir, recursive: true);
        }
        catch (IOException)
        {
            // Best-effort cleanup.
        }
    }

    [Fact]
    public async Task Local_environment_uses_local_file_storage_under_data_directory_by_default()
    {
        using var host = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment(LocalEnvironment.EnvironmentName);
            // Only Local:DataDirectory — intentionally NO Storage:* settings.
            builder.UseSetting("Local:DataDirectory", _dataDir);
            builder.ConfigureServices(services =>
            {
                services.RemoveAll<IPdfRenderer>();
                services.AddSingleton<IPdfRenderer>(new StubPdfRenderer());
            });
        });

        using var client = host.CreateClient();

        // Exchange DPAPI-protected local-client.key for an owner token.
        var secret = LocalClientSecret.TryReadBase64(Path.Combine(_dataDir, "server", "local-client.key"));
        Assert.NotNull(secret);
        var tokenResponse = await client.PostJsonAsync("/api/v1/local/token", new LocalTokenRequest(secret));
        Assert.Equal(HttpStatusCode.OK, tokenResponse.StatusCode);
        var token = (await tokenResponse.Content.ReadFromJsonAsync<LocalTokenResponse>(Ct))!.AccessToken;
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);

        // 1. Create an offer, request upload URL, PUT bytes to /api/v1/storage/*, confirm, download and verify bytes.
        var createOffer = await client.PostJsonAsync(
            "/api/v1/offers",
            new { title = "Local Storage Test", company = "Acme", workMode = "Remote", stageId = 1 });
        Assert.Equal(HttpStatusCode.Created, createOffer.StatusCode);
        var offerId = (await createOffer.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("id").GetGuid();

        var offerDetails = await client.GetFromJsonAsync<JsonElement>($"/api/v1/offers/{offerId}", Ct);
        var folderId = offerDetails.GetProperty("folders")[0].GetProperty("id").GetGuid();

        var payload = Encoding.UTF8.GetBytes("hello local storage under custom data directory");
        var sha256 = Convert.ToHexStringLower(SHA256.HashData(payload));

        using var uploadUrlReq = new HttpRequestMessage(HttpMethod.Post, $"/api/v1/offers/{offerId}/files/upload-url")
        {
            Content = JsonContent.Create(new { folderId, fileName = "notes.txt", sizeBytes = payload.Length, sha256, source = "Desktop" }),
        };
        uploadUrlReq.Headers.Add("Idempotency-Key", Guid.NewGuid().ToString());
        using var uploadUrlResp = await client.SendAsync(uploadUrlReq, Ct);
        Assert.Equal(HttpStatusCode.OK, uploadUrlResp.StatusCode);
        var uploadJson = await uploadUrlResp.Content.ReadFromJsonAsync<JsonElement>(Ct);
        var fileId = uploadJson.GetProperty("fileId").GetGuid();
        var uploadUrl = new Uri(uploadJson.GetProperty("uploadUrl").GetString()!);

        using var putReq = new HttpRequestMessage(HttpMethod.Put, uploadUrl.PathAndQuery)
        {
            Content = new ByteArrayContent(payload),
        };
        putReq.Content.Headers.ContentType = new MediaTypeHeaderValue("text/plain");
        using var putResp = await client.SendAsync(putReq, Ct);
        Assert.Equal(HttpStatusCode.Created, putResp.StatusCode);

        var confirmResp = await client.PostAsync($"/api/v1/files/{fileId}/confirm", content: null, Ct);
        Assert.Equal(HttpStatusCode.OK, confirmResp.StatusCode);

        var downloadJson = await client.GetFromJsonAsync<JsonElement>($"/api/v1/files/{fileId}/download-url", Ct);
        var downloadUrl = new Uri(downloadJson.GetProperty("url").GetString()!);
        var downloaded = await client.GetByteArrayAsync(downloadUrl.PathAndQuery, Ct);
        Assert.Equal(payload, downloaded);

        // Files must live under <_dataDir>/server/files, never in the default OS data folder.
        var filesDir = Path.Combine(_dataDir, "server", "files");
        Assert.True(Directory.Exists(filesDir), $"Expected local storage root at {filesDir}");
        Assert.NotEmpty(Directory.GetFiles(filesDir, "*", SearchOption.AllDirectories));

        // 2. Create a CV and render its PDF into LocalFileStorage, then download it.
        var cvPayload = new
        {
            name = "Local Storage CV",
            content = new
            {
                schemaVersion = 1,
                settings = new { template = "classic", accentColor = "#1D4ED8", fontScale = 1.0, language = "en" },
                personal = new { fullName = "Ada Lovelace", title = "Engineer", email = "ada@example.com", phone = "", location = "Warsaw", links = Array.Empty<object>() },
                summary = "Test",
                experience = Array.Empty<object>(),
                education = Array.Empty<object>(),
                skills = Array.Empty<object>(),
                projects = Array.Empty<object>(),
                languages = Array.Empty<object>(),
                certifications = Array.Empty<object>(),
            },
        };
        var createCv = await client.PostJsonAsync("/api/v1/cvs", cvPayload);
        Assert.Equal(HttpStatusCode.Created, createCv.StatusCode);
        var cvId = (await createCv.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("id").GetGuid();

        var pdfResp = await client.PostAsync($"/api/v1/cvs/{cvId}/versions/1/pdf", content: null, Ct);
        Assert.Equal(HttpStatusCode.OK, pdfResp.StatusCode);
        var pdfUrl = new Uri((await pdfResp.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("url").GetString()!);
        var pdfBytes = await client.GetByteArrayAsync(pdfUrl.PathAndQuery, Ct);
        Assert.StartsWith("%PDF-", Encoding.ASCII.GetString(pdfBytes), StringComparison.Ordinal);
    }

    private sealed class StubPdfRenderer : IPdfRenderer
    {
        private static readonly byte[] MinimalPdf = Encoding.ASCII.GetBytes("%PDF-1.4\n%%EOF\n");

        public Task<Jmac.SharedKernel.Results.Result<byte[]>> RenderAsync(string content, CancellationToken cancellationToken) =>
            Task.FromResult(Jmac.SharedKernel.Results.Result<byte[]>.Success(MinimalPdf));
    }
}
