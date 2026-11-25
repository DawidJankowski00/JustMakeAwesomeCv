using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using Jmac.Api.IntegrationTests.Infrastructure;
using Jmac.Infrastructure.Files;
using Jmac.Modules.Offers.Domain;
using Jmac.Modules.Offers.Features;
using Jmac.SharedKernel.Files;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Time.Testing;

namespace Jmac.Api.IntegrationTests;

/// <summary>
/// Integration tests for <see cref="LocalFileStorage"/> and the HMAC-signed <c>/api/v1/storage</c> endpoints.
/// </summary>
public sealed class StorageTests(ApiFactory factory) : IDisposable
{
    private static readonly byte[] Pdf = Encoding.ASCII.GetBytes("%PDF-1.7\n% local storage test\n%%EOF\n");

    /// <summary>A lock that is not released again fails its test instead of stopping the run.</summary>
    private const int LockTimeoutMs = 60_000;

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
    public async Task Offer_file_round_trip_with_local_provider_returns_only_content_type_header()
    {
        var root = CreateTempStorageRoot();
        using var local = CreateLocalStorageHost(root);
        using var client = CreateAuthenticatedClient(local);

        var offer = await CreateOfferAsync(client);
        var folder = offer.Folders.Single(f => f.Kind == FolderKind.RecruitmentTask);
        var upload = await RequestUploadAsync(client, offer.Id, folder.Id, "Zadanie rekrutacyjne.pdf", Pdf);

        // Local provider requires only Content-Type (no Azure Blob headers).
        Assert.Single(upload.RequiredHeaders);
        Assert.Equal("application/pdf", upload.RequiredHeaders["Content-Type"]);
        Assert.False(upload.RequiredHeaders.ContainsKey("x-ms-blob-type"));

        using var anonymous = local.CreateClient();
        var putResponse = await PutToSignedUrlAsync(anonymous, upload, Pdf);
        Assert.Equal(HttpStatusCode.Created, putResponse.StatusCode);

        var confirm = await client.PostJsonAsync<object?>($"/api/v1/files/{upload.FileId}/confirm", null);
        Assert.Equal(HttpStatusCode.OK, confirm.StatusCode);

        var files = await client.GetJsonAsync<List<FileResponse>>($"/api/v1/offers/{offer.Id}/files");
        var file = Assert.Single(files);
        Assert.Equal(FileStatus.Available, file.Status);
        Assert.Equal(Convert.ToHexStringLower(SHA256.HashData(Pdf)), file.Sha256);

        var download = await client.GetJsonAsync<DownloadUrlResponse>($"/api/v1/files/{upload.FileId}/download-url");
        var downloadResponse = await anonymous.GetAsync(download.Url, Ct);
        Assert.Equal(HttpStatusCode.OK, downloadResponse.StatusCode);
        Assert.Contains("attachment; filename*=UTF-8''Zadanie%20rekrutacyjne.pdf", downloadResponse.Content.Headers.ContentDisposition?.ToString());
        Assert.Equal(Pdf, await downloadResponse.Content.ReadAsByteArrayAsync(Ct));

        var delete = await client.DeleteAsync(new Uri($"/api/v1/files/{upload.FileId}", UriKind.Relative), Ct);
        Assert.Equal(HttpStatusCode.NoContent, delete.StatusCode);
        Assert.Empty(Directory.GetFiles(root, "*", SearchOption.AllDirectories));
    }

    [Fact]
    public async Task Expired_upload_and_download_signatures_are_refused_with_403()
    {
        var root = CreateTempStorageRoot();
        var clock = new FakeTimeProvider(DateTimeOffset.UtcNow);
        using var local = CreateLocalStorageHost(root, clock);
        using var client = CreateAuthenticatedClient(local);
        using var anonymous = local.CreateClient();

        var offer = await CreateOfferAsync(client);
        var upload = await RequestUploadAsync(client, offer.Id, offer.Folders[0].Id, "cv.pdf", Pdf);

        // Upload before expiry succeeds; capture a download URL before advancing the clock.
        Assert.Equal(HttpStatusCode.Created, (await PutToSignedUrlAsync(anonymous, upload, Pdf)).StatusCode);
        (await client.PostJsonAsync<object?>($"/api/v1/files/{upload.FileId}/confirm", null)).EnsureSuccessStatusCode();
        var download = await client.GetJsonAsync<DownloadUrlResponse>($"/api/v1/files/{upload.FileId}/download-url");

        clock.Advance(LocalStorageSigner.Lifetime + TimeSpan.FromSeconds(1));

        var expiredPut = await PutToSignedUrlAsync(anonymous, upload, Pdf);
        var expiredGet = await anonymous.GetAsync(download.Url, Ct);

        Assert.Equal(HttpStatusCode.Forbidden, expiredPut.StatusCode);
        Assert.Equal("storage_signature_invalid", (await expiredPut.ReadProblemAsync()).Code);
        Assert.Equal(HttpStatusCode.Forbidden, expiredGet.StatusCode);
        Assert.Equal("storage_signature_invalid", (await expiredGet.ReadProblemAsync()).Code);
    }

    [Fact]
    public async Task Forged_other_method_other_key_and_other_content_type_signatures_are_refused_with_403()
    {
        var root = CreateTempStorageRoot();
        using var local = CreateLocalStorageHost(root);
        using var client = CreateAuthenticatedClient(local);
        using var anonymous = local.CreateClient();

        var offer = await CreateOfferAsync(client);
        var upload = await RequestUploadAsync(client, offer.Id, offer.Folders[0].Id, "cv.pdf", Pdf);

        // 1. Forged signature.
        var forgedUri = new Uri(upload.UploadUrl.AbsoluteUri.Replace("sig=", "sig=AAAA", StringComparison.Ordinal));
        using (var forgedReq = CreatePutRequest(forgedUri, "application/pdf", Pdf))
        {
            Assert.Equal(HttpStatusCode.Forbidden, (await anonymous.SendAsync(forgedReq, Ct)).StatusCode);
        }

        // 2. Other HTTP method: GET on an upload URL.
        Assert.Equal(HttpStatusCode.Forbidden, (await anonymous.GetAsync(upload.UploadUrl, Ct)).StatusCode);

        // 3. Other key with the exact same query string.
        var otherKeyUri = new Uri(local.Server.BaseAddress, $"/api/v1/storage/users/other/key{upload.UploadUrl.Query}");
        using (var otherKeyReq = CreatePutRequest(otherKeyUri, "application/pdf", Pdf))
        {
            Assert.Equal(HttpStatusCode.Forbidden, (await anonymous.SendAsync(otherKeyReq, Ct)).StatusCode);
        }

        // 4. Other Content-Type header than the signed ct parameter.
        using (var wrongCtReq = CreatePutRequest(upload.UploadUrl, "text/plain", Pdf))
        {
            Assert.Equal(HttpStatusCode.Forbidden, (await anonymous.SendAsync(wrongCtReq, Ct)).StatusCode);
        }

        // Upload validly, then test other method (PUT on download URL) and tampered filename on GET.
        Assert.Equal(HttpStatusCode.Created, (await PutToSignedUrlAsync(anonymous, upload, Pdf)).StatusCode);
        (await client.PostJsonAsync<object?>($"/api/v1/files/{upload.FileId}/confirm", null)).EnsureSuccessStatusCode();
        var download = await client.GetJsonAsync<DownloadUrlResponse>($"/api/v1/files/{upload.FileId}/download-url");

        using (var putOnDownload = CreatePutRequest(download.Url, "application/pdf", Pdf))
        {
            Assert.Equal(HttpStatusCode.Forbidden, (await anonymous.SendAsync(putOnDownload, Ct)).StatusCode);
        }

        var tamperedFn = new Uri(download.Url.AbsoluteUri.Replace("fn=cv.pdf", "fn=evil.pdf", StringComparison.Ordinal));
        Assert.Equal(HttpStatusCode.Forbidden, (await anonymous.GetAsync(tamperedFn, Ct)).StatusCode);
    }

    [Fact]
    public async Task Upload_of_25_mb_plus_1_byte_is_refused_and_leaves_nothing_on_disk()
    {
        var root = CreateTempStorageRoot();
        using var local = CreateLocalStorageHost(root);
        using var client = CreateAuthenticatedClient(local);
        using var anonymous = local.CreateClient();

        var offer = await CreateOfferAsync(client);
        var upload = await RequestUploadAsync(client, offer.Id, offer.Folders[0].Id, "big.pdf", Pdf);

        // Stream 25 MB + 1 byte without Content-Length (forces streaming enforcement while reading).
        using var oversizedContent = new StreamingZeroContent(FileRules.MaxSizeBytes + 1);
        oversizedContent.Headers.ContentType = new MediaTypeHeaderValue("application/pdf");
        using var request = new HttpRequestMessage(HttpMethod.Put, upload.UploadUrl) { Content = oversizedContent };

        var response = await anonymous.SendAsync(request, Ct);

        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, response.StatusCode);
        Assert.Equal("file_too_large", (await response.ReadProblemAsync()).Code);
        Assert.Empty(Directory.GetFiles(root, "*", SearchOption.AllDirectories));
    }

    [Fact]
    public async Task Streaming_write_over_limit_returns_too_large_and_cleans_up_temp_file()
    {
        var root = CreateTempStorageRoot();
        using var local = CreateLocalStorageHost(root);
        var storage = local.Services.GetRequiredService<LocalFileStorage>();
        const long limit = 128 * 1024;
        await using var stream = new MemoryStream(new byte[limit + 1]);

        var outcome = await storage.WriteStreamAsync("users/u1/offers/o1/over", stream, limit, Ct);

        Assert.Equal(LocalUploadOutcome.TooLarge, outcome);
        Assert.Empty(Directory.GetFiles(root, "*", SearchOption.AllDirectories));
    }

    [Theory]
    [InlineData("../escape")]
    [InlineData("users/../../escape")]
    [InlineData(@"users\..\escape")]
    [InlineData("users%2F..%2F..%2Fx")]
    [InlineData("/etc/passwd")]
    [InlineData(@"C:\Windows\win.ini")]
    [InlineData("users/a:stream")]
    [InlineData("users/./a")]
    [InlineData("users//a")]
    [InlineData("users/bad.")]
    [InlineData("users/bad ")]
    public void Traversal_and_invalid_keys_are_refused(string badKey)
    {
        var root = CreateTempStorageRoot();
        using var local = CreateLocalStorageHost(root);
        var storage = local.Services.GetRequiredService<LocalFileStorage>();

        Assert.Throws<ArgumentException>(() => storage.ValidateAndResolvePath(badKey));
    }

    [Fact]
    public async Task Traversal_put_request_is_refused_and_writes_nothing_outside_root()
    {
        var root = CreateTempStorageRoot();
        using var local = CreateLocalStorageHost(root);
        using var anonymous = local.CreateClient();

        var response = await anonymous.PutAsync(
            new Uri("/api/v1/storage/users%2F..%2F..%2Fx?exp=9999999999&ct=application/pdf&sig=AAAA", UriKind.Relative),
            new ByteArrayContent(Pdf),
            Ct);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.False(File.Exists(Path.Combine(Path.GetDirectoryName(root)!, "x")));
    }

    [Fact]
    public async Task Reparse_point_under_storage_root_is_refused()
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        var root = CreateTempStorageRoot();
        var outside = CreateTempStorageRoot();
        var junction = Path.Combine(root, "link");
        using var process = Process.Start(new ProcessStartInfo("cmd.exe", $"/c mklink /J \"{junction}\" \"{outside}\"")
        {
            CreateNoWindow = true,
            UseShellExecute = false,
        })!;
        await process.WaitForExitAsync(Ct);
        Assert.Equal(0, process.ExitCode);

        using var local = CreateLocalStorageHost(root);
        var storage = local.Services.GetRequiredService<LocalFileStorage>();

        try
        {
            const string key = "link/file.pdf";
            var linked = Path.Combine(outside, "file.pdf");
            await File.WriteAllBytesAsync(linked, Pdf, Ct);
            Assert.Throws<ArgumentException>(() => storage.ValidateAndResolvePath(key));
            await Assert.ThrowsAsync<ArgumentException>(() => storage.GetAsync(key, Ct));
            await Assert.ThrowsAsync<ArgumentException>(() => storage.ReadAllAsync(key, Ct));
            await Assert.ThrowsAsync<ArgumentException>(() => storage.ReadHeaderAsync(key, 8, Ct));
            await Assert.ThrowsAsync<ArgumentException>(() => storage.OpenReadAsync(key, Ct));
            await Assert.ThrowsAsync<ArgumentException>(() => storage.DeleteAsync(key, Ct));
            await Assert.ThrowsAsync<ArgumentException>(() => storage.PutAsync(key, Pdf, "application/pdf", Ct));
            Assert.True(File.Exists(linked));
        }
        finally
        {
            if (Directory.Exists(junction))
            {
                Directory.Delete(junction, recursive: false);
            }
        }
    }

    [Fact]
    public async Task Interrupted_upload_leaves_no_file_on_disk()
    {
        var root = CreateTempStorageRoot();
        using var local = CreateLocalStorageHost(root);
        var storage = local.Services.GetRequiredService<LocalFileStorage>();

        await using var failingStream = new FailingMidStream(failAfterBytes: 64 * 1024);

        await Assert.ThrowsAsync<IOException>(() =>
            storage.WriteStreamAsync("users/u1/offers/o1/f1", failingStream, FileRules.MaxSizeBytes, Ct));

        Assert.Empty(Directory.GetFiles(root, "*", SearchOption.AllDirectories));
    }

    [Fact]
    public async Task Corrupted_storage_signing_key_is_moved_aside_and_regenerated()
    {
        var root = CreateTempStorageRoot();
        var serverDir = Path.GetDirectoryName(root)!;
        var signingKeyPath = Path.Combine(serverDir, "storage-signing.key");
        var keysDir = Path.Combine(serverDir, "keys");
        Uri oldDownloadUrl;
        Guid fileId;
        var subject = $"storage-recover-{Guid.NewGuid():N}";

        using (var firstHost = CreateLocalStorageHost(root))
        {
            using var firstClient = firstHost.CreateClient();
            firstClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", TestTokens.For(subject));
            using var firstAnon = firstHost.CreateClient();

            var offer = await CreateOfferAsync(firstClient);
            var upload = await RequestUploadAsync(firstClient, offer.Id, offer.Folders[0].Id, "cv.pdf", Pdf);
            Assert.Equal(HttpStatusCode.Created, (await PutToSignedUrlAsync(firstAnon, upload, Pdf)).StatusCode);
            (await firstClient.PostJsonAsync<object?>($"/api/v1/files/{upload.FileId}/confirm", null)).EnsureSuccessStatusCode();
            fileId = upload.FileId;
            oldDownloadUrl = (await firstClient.GetJsonAsync<DownloadUrlResponse>($"/api/v1/files/{fileId}/download-url")).Url;
        }

        Assert.True(File.Exists(signingKeyPath));
        Assert.NotEmpty(Directory.GetFiles(keysDir, "key-*.xml"));

        // Corrupt storage-signing.key (simulates backup restored on another Windows profile).
        await File.WriteAllBytesAsync(signingKeyPath, [0xDE, 0xAD, 0xBE, 0xEF, 0x01, 0x02], Ct);

        using var restartedHost = CreateLocalStorageHost(root);
        using var client = restartedHost.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", TestTokens.For(subject));
        using var anonymous = restartedHost.CreateClient();

        // A new signed upload/download round trip succeeds and moves the unreadable key aside.
        var offer2 = await CreateOfferAsync(client);
        var upload2 = await RequestUploadAsync(client, offer2.Id, offer2.Folders[0].Id, "recovered.pdf", Pdf);
        Assert.NotEmpty(Directory.GetFiles(serverDir, "storage-signing.key.unreadable-*"));
        Assert.Equal(HttpStatusCode.Created, (await PutToSignedUrlAsync(anonymous, upload2, Pdf)).StatusCode);
        (await client.PostJsonAsync<object?>($"/api/v1/files/{upload2.FileId}/confirm", null)).EnsureSuccessStatusCode();

        var download2 = await client.GetJsonAsync<DownloadUrlResponse>($"/api/v1/files/{upload2.FileId}/download-url");
        var downloaded = await anonymous.GetAsync(download2.Url, Ct);
        Assert.Equal(HttpStatusCode.OK, downloaded.StatusCode);
        Assert.Equal(Pdf, await downloaded.Content.ReadAsByteArrayAsync(Ct));

        // URL signed by the previous key is rejected.
        Assert.Equal(HttpStatusCode.Forbidden, (await anonymous.GetAsync(oldDownloadUrl, Ct)).StatusCode);
    }

    [Theory]
    [InlineData("Development")]
    [InlineData("Testing")]
    [InlineData("Production")]
    public void Non_local_environment_without_storage_root_never_uses_default_data_folder(string environmentName)
    {
        var defaultDataDir = Path.GetFullPath(Jmac.SharedKernel.Local.LocalDataPaths.DefaultDataDirectory())
            .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;
        var tempDb = Path.Combine(CreateTempStorageRoot(), "jmac.db");

        using var host = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment(environmentName);
            builder.UseSetting("ConnectionStrings:jmacdb", $"Data Source={tempDb}");
            builder.UseSetting("Database:MigrateOnStartup", "false");
            builder.UseSetting("Auth:Audience", "api://jmac-local");
        });

        var storage = host.Services.GetRequiredService<LocalFileStorage>();
        var options = host.Services.GetRequiredService<Microsoft.Extensions.Options.IOptions<LocalStorageOptions>>().Value;
        var comparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;

        Assert.False(
            storage.RootPath.StartsWith(defaultDataDir, comparison),
            $"Storage root '{storage.RootPath}' must not be inside default data directory '{defaultDataDir}' in environment '{environmentName}'.");
        Assert.False(
            options.ResolveSigningKeyPath().StartsWith(defaultDataDir, comparison),
            $"Signing key path '{options.ResolveSigningKeyPath()}' must not be inside default data directory '{defaultDataDir}' in environment '{environmentName}'.");
    }

    [Fact]
    public async Task Replacing_a_key_while_a_reader_holds_it_open_succeeds_and_later_reads_see_new_bytes()
    {
        var root = CreateTempStorageRoot();
        using var local = CreateLocalStorageHost(root);
        var storage = local.Services.GetRequiredService<LocalFileStorage>();
        const string key = "users/u1/cvs/concurrent.pdf";
        var v1 = Encoding.ASCII.GetBytes("%PDF-1.7 version-1\n%%EOF\n");
        var v2 = Encoding.ASCII.GetBytes("%PDF-1.7 version-2-updated\n%%EOF\n");

        await storage.PutAsync(key, v1, "application/pdf", Ct);

        await using (var reader = await storage.OpenReadAsync(key, Ct))
        {
            Assert.NotNull(reader);
            // Replace the same key while the reader still holds an open handle.
            await storage.PutAsync(key, v2, "application/pdf", Ct);

            using var firstCopy = new MemoryStream();
            await reader.CopyToAsync(firstCopy, Ct);
            Assert.Equal(v1, firstCopy.ToArray());
        }

        await using var nextReader = await storage.OpenReadAsync(key, Ct);
        Assert.NotNull(nextReader);
        using var secondCopy = new MemoryStream();
        await nextReader.CopyToAsync(secondCopy, Ct);
        Assert.Equal(v2, secondCopy.ToArray());
    }

    [Fact(Timeout = LockTimeoutMs)]
    public async Task Concurrent_writes_and_reads_on_the_same_key_all_succeed()
    {
        var ct = TestContext.Current.CancellationToken;
        var root = CreateTempStorageRoot();
        using var local = CreateLocalStorageHost(root);
        var storage = local.Services.GetRequiredService<LocalFileStorage>();
        const string key = "users/u1/cvs/parallel.pdf";
        var payload = Encoding.ASCII.GetBytes("%PDF-1.7 parallel-write\n%%EOF\n");

        await storage.PutAsync(key, payload, "application/pdf", ct);

        var tasks = new List<Task>();
        for (var i = 0; i < 16; i++)
        {
            tasks.Add(Task.Run(() => storage.PutAsync(key, payload, "application/pdf", ct), ct));
            tasks.Add(Task.Run(async () =>
            {
                // Never missing: it is stored all the time, only replaced.
                Assert.Equal(payload.Length, (await storage.GetAsync(key, ct))?.SizeBytes);
                await using var stream = await storage.OpenReadAsync(key, ct);
                Assert.NotNull(stream);
                using var copy = new MemoryStream();
                await stream.CopyToAsync(copy, ct);
                Assert.Equal(payload, copy.ToArray());
            }, ct));
        }

        await Task.WhenAll(tasks);

        await using var finalReader = await storage.OpenReadAsync(key, ct);
        Assert.NotNull(finalReader);
        using var finalCopy = new MemoryStream();
        await finalReader.CopyToAsync(finalCopy, ct);
        Assert.Equal(payload, finalCopy.ToArray());
    }

    [Fact(Timeout = LockTimeoutMs)]
    public async Task Reading_during_a_replacement_waits_for_the_new_content()
    {
        var ct = TestContext.Current.CancellationToken;
        using var local = CreateLocalStorageHost(CreateTempStorageRoot());
        using var anonymous = local.CreateClient();
        var storage = local.Services.GetRequiredService<LocalFileStorage>();
        const string key = "users/u1/cvs/moved-aside.pdf";
        var replacement = Encoding.ASCII.GetBytes("%PDF-1.7 the replacement\n%%EOF\n");
        await storage.PutAsync(key, Pdf, "application/pdf", ct);
        var download = await storage.GetDownloadUrlAsync(key, "cv.pdf", ct);
        var path = storage.ValidateAndResolvePath(key);

        Task<StoredObject?> info;
        Task<byte[]?> content;
        Task<byte[]> header;
        Task<FileStream?> opened;
        Task<byte[]> downloaded;
        var gate = LocalFileStorage.GateFor(path);
        await gate.WaitAsync(ct);
        try
        {
            // The middle of a replacement: the old file is aside and the new one not in its place yet.
            File.Move(path, path + ".old");
            info = storage.GetAsync(key, ct);
            content = storage.ReadAllAsync(key, ct);
            header = storage.ReadHeaderAsync(key, 12, ct);
            opened = storage.OpenReadAsync(key, ct);
            downloaded = anonymous.GetByteArrayAsync(new Uri(download.Url.PathAndQuery, UriKind.Relative), ct);
            await Task.Delay(TimeSpan.FromMilliseconds(500), ct);
            Assert.All<Task>([info, content, header, opened, downloaded], read => Assert.False(read.IsCompleted));

            await File.WriteAllBytesAsync(path, replacement, ct);
        }
        finally
        {
            gate.Release();
        }

        Assert.Equal(replacement.Length, (await info)?.SizeBytes);
        Assert.Equal(replacement, await content);
        Assert.Equal(replacement[..12], await header);
        Assert.Equal(replacement, await downloaded);
        await using var stream = await opened;
        Assert.Equal(replacement.Length, stream?.Length);
    }

    [Fact(Timeout = LockTimeoutMs)]
    public async Task Deleting_during_a_replacement_deletes_the_new_content()
    {
        var ct = TestContext.Current.CancellationToken;
        using var local = CreateLocalStorageHost(CreateTempStorageRoot());
        var storage = local.Services.GetRequiredService<LocalFileStorage>();
        const string key = "users/u1/cvs/deleted.pdf";
        await storage.PutAsync(key, Pdf, "application/pdf", ct);
        var path = storage.ValidateAndResolvePath(key);

        Task deleted;
        var gate = LocalFileStorage.GateFor(path);
        await gate.WaitAsync(ct);
        try
        {
            File.Move(path, path + ".old");
            deleted = storage.DeleteAsync(key, ct);
            Assert.False(deleted.IsCompleted);
            await File.WriteAllBytesAsync(path, Pdf, ct);
        }
        finally
        {
            gate.Release();
        }

        await deleted;
        Assert.False(File.Exists(path));
    }

    [Fact(Timeout = LockTimeoutMs)]
    public async Task A_file_that_is_there_is_read_without_waiting()
    {
        var ct = TestContext.Current.CancellationToken;
        using var local = CreateLocalStorageHost(CreateTempStorageRoot());
        var storage = local.Services.GetRequiredService<LocalFileStorage>();
        const string key = "users/u1/cvs/there.pdf";
        await storage.PutAsync(key, Pdf, "application/pdf", ct);
        var gate = LocalFileStorage.GateFor(storage.ValidateAndResolvePath(key));
        await gate.WaitAsync(ct);
        try
        {
            Assert.Equal(Pdf.Length, (await storage.GetAsync(key, ct))?.SizeBytes);
            Assert.Equal(Pdf, await storage.ReadAllAsync(key, ct));
        }
        finally
        {
            gate.Release();
        }
    }

    [Fact(Timeout = LockTimeoutMs)]
    public async Task A_missing_file_is_no_failure()
    {
        var ct = TestContext.Current.CancellationToken;
        using var local = CreateLocalStorageHost(CreateTempStorageRoot());
        var storage = local.Services.GetRequiredService<LocalFileStorage>();
        const string key = "users/nobody/cvs/missing.pdf";

        Assert.Null(await storage.GetAsync(key, ct));
        Assert.Null(await storage.ReadAllAsync(key, ct));
        Assert.Null(await storage.OpenReadAsync(key, ct));
        Assert.Empty(await storage.ReadHeaderAsync(key, 8, ct));
        await storage.DeleteAsync(key, ct);
    }

    public static TheoryData<Exception> LostWhileReading => [new FileNotFoundException(), new DirectoryNotFoundException(), new IOException(), new UnauthorizedAccessException()];

    [Theory(Timeout = LockTimeoutMs)]
    [MemberData(nameof(LostWhileReading), DisableDiscoveryEnumeration = true)]
    public async Task A_file_lost_between_two_looks_is_read_again(Exception lost)
    {
        var ct = TestContext.Current.CancellationToken;
        var reads = 0;

        var found = await LocalFileStorage.ReadSettledAsync("x", () => ++reads == 1 ? throw lost : "content", ct);

        Assert.Equal("content", found);
        Assert.Equal(2, reads);
    }

    [Fact(Timeout = LockTimeoutMs)]
    public async Task A_file_gone_for_good_is_missing_and_any_other_failure_is_reported()
    {
        var ct = TestContext.Current.CancellationToken;
        static string? Fail(Exception failure) => throw failure;

        Assert.Null(await LocalFileStorage.ReadSettledAsync("x", () => Fail(new FileNotFoundException()), ct));
        Assert.Null(await LocalFileStorage.ReadSettledAsync("x", () => Fail(new DirectoryNotFoundException()), ct));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => LocalFileStorage.ReadSettledAsync("x", () => Fail(new UnauthorizedAccessException()), ct));
        await Assert.ThrowsAsync<IOException>(() => LocalFileStorage.ReadSettledAsync("x", () => Fail(new IOException()), ct));

        // A link is refused at once.
        var reads = 0;
        await Assert.ThrowsAsync<ArgumentException>(() => LocalFileStorage.ReadSettledAsync("x", () => Fail(new ArgumentException($"{++reads}")), ct));
        Assert.Equal(1, reads);

        // The lock is free again after each of them.
        Assert.Equal("content", await LocalFileStorage.ReadSettledAsync("x", () => ++reads == 2 ? null : "content", ct));
    }

    [Fact]
    public async Task Signed_urls_use_local_port_instead_of_request_host_header()
    {
        var root = CreateTempStorageRoot();
        using var local = factory.WithWebHostBuilder(builder =>
        {
            builder.UseSetting("Storage:RootPath", root);
            builder.UseSetting("Storage:EnsureContainer", "false");
            builder.UseSetting("Database:MigrateOnStartup", "false");
            builder.UseSetting("Local:Port", "47999");
        });
        using var client = CreateAuthenticatedClient(local);
        var offer = await CreateOfferAsync(client);

        using var request = new HttpRequestMessage(HttpMethod.Post, $"/api/v1/offers/{offer.Id}/files/upload-url")
        {
            Content = new StringContent(
                System.Text.Json.JsonSerializer.Serialize(
                    new RequestUploadRequest(offer.Folders[0].Id, "cv.pdf", Pdf.Length, Convert.ToHexStringLower(SHA256.HashData(Pdf))),
                    System.Text.Json.JsonSerializerOptions.Web),
                Encoding.UTF8,
                "application/json"),
        };
        request.Headers.Host = "evil.example:1234";

        var response = await client.SendAsync(request, Ct);
        response.EnsureSuccessStatusCode();
        var upload = await response.ReadJsonAsync<UploadUrlResponse>();

        Assert.StartsWith("http://127.0.0.1:47999/api/v1/storage/", upload.UploadUrl.AbsoluteUri, StringComparison.Ordinal);
    }

    private string CreateTempStorageRoot()
    {
        var parent = Path.Combine(Path.GetTempPath(), $"jmac-storage-test-{Guid.NewGuid():N}");
        var filesRoot = Path.Combine(parent, "files");
        Directory.CreateDirectory(filesRoot);
        _tempDirs.Add(parent);
        return filesRoot;
    }

    private WebApplicationFactory<Program> CreateLocalStorageHost(string filesRoot, TimeProvider? timeProvider = null) =>
        factory.WithWebHostBuilder(builder =>
        {
            builder.UseSetting("Storage:RootPath", filesRoot);
            builder.UseSetting("Storage:EnsureContainer", "false");
            builder.UseSetting("Database:MigrateOnStartup", "false");

            if (timeProvider is not null)
            {
                builder.ConfigureServices(services =>
                {
                    services.RemoveAll<TimeProvider>();
                    services.AddSingleton(timeProvider);
                });
            }
        });

    private static HttpClient CreateAuthenticatedClient(WebApplicationFactory<Program> host)
    {
        var client = host.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", TestTokens.For($"storage-{Guid.NewGuid():N}"));
        return client;
    }

    private static async Task<OfferDetails> CreateOfferAsync(HttpClient client) =>
        await (await client.PostJsonAsync("/api/v1/offers", new CreateOfferRequest(null, "Developer", "Acme"))).ReadJsonAsync<OfferDetails>();

    private static async Task<UploadUrlResponse> RequestUploadAsync(HttpClient client, Guid offerId, Guid folderId, string fileName, byte[] content)
    {
        var response = await client.PostJsonAsync(
            $"/api/v1/offers/{offerId}/files/upload-url",
            new RequestUploadRequest(folderId, fileName, content.Length, Convert.ToHexStringLower(SHA256.HashData(content))));
        response.EnsureSuccessStatusCode();
        return await response.ReadJsonAsync<UploadUrlResponse>();
    }

    private static async Task<HttpResponseMessage> PutToSignedUrlAsync(HttpClient storageClient, UploadUrlResponse upload, byte[] content)
    {
        using var request = new HttpRequestMessage(HttpMethod.Put, upload.UploadUrl) { Content = new ByteArrayContent(content) };
        foreach (var (name, value) in upload.RequiredHeaders)
        {
            if (!request.Headers.TryAddWithoutValidation(name, value))
            {
                request.Content.Headers.TryAddWithoutValidation(name, value);
            }
        }

        return await storageClient.SendAsync(request, Ct);
    }

    private static HttpRequestMessage CreatePutRequest(Uri uri, string contentType, byte[] content)
    {
        var request = new HttpRequestMessage(HttpMethod.Put, uri) { Content = new ByteArrayContent(content) };
        request.Content.Headers.ContentType = new MediaTypeHeaderValue(contentType);
        return request;
    }

    /// <summary>Streams <paramref name="totalBytes"/> of zero bytes without advertising Content-Length.</summary>
    private sealed class StreamingZeroContent(long totalBytes) : HttpContent
    {
        protected override async Task SerializeToStreamAsync(Stream stream, TransportContext? context)
        {
            var chunk = new byte[64 * 1024];
            var remaining = totalBytes;
            while (remaining > 0)
            {
                var toWrite = (int)Math.Min(chunk.Length, remaining);
                await stream.WriteAsync(chunk.AsMemory(0, toWrite));
                remaining -= toWrite;
            }
        }

        protected override bool TryComputeLength(out long length)
        {
            length = -1;
            return false;
        }
    }

    /// <summary>Simulates a client disconnect mid-upload by throwing an <see cref="IOException"/>.</summary>
    private sealed class FailingMidStream(int failAfterBytes) : Stream
    {
        private int _emitted;

        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }

        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            if (_emitted >= failAfterBytes)
            {
                throw new IOException("Simulated client disconnect mid-upload.");
            }

            var toEmit = Math.Min(buffer.Length, failAfterBytes - _emitted);
            buffer.Span[..toEmit].Clear();
            _emitted += toEmit;
            return ValueTask.FromResult(toEmit);
        }

        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        public override void Flush() => throw new NotSupportedException();
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }
}
