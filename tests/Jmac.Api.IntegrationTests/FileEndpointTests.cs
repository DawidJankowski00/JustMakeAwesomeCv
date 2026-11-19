using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using Jmac.Api.IntegrationTests.Infrastructure;
using Jmac.Modules.Offers.Domain;
using Jmac.Modules.Offers.Features;

namespace Jmac.Api.IntegrationTests;

/// <summary>Upload and download through signed URLs against Azurite (Blob Storage emulator).</summary>
public sealed class FileEndpointTests(ApiFactory factory)
{
    private static readonly byte[] Pdf = Encoding.ASCII.GetBytes("%PDF-1.7\n% test document\n%%EOF\n");

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task File_is_uploaded_confirmed_listed_downloaded_and_deleted()
    {
        var client = factory.CreateClientForNewUser();
        var offer = await CreateOfferAsync(client);
        var folder = offer.Folders.Single(f => f.Kind == FolderKind.RecruitmentTask);

        var upload = await RequestUploadAsync(client, offer.Id, folder.Id, "Zadanie rekrutacyjne.pdf", Pdf);
        await PutBlobAsync(upload, Pdf);
        var confirm = await client.PostJsonAsync<object?>($"/api/v1/files/{upload.FileId}/confirm", null);
        var files = await client.GetJsonAsync<List<FileResponse>>($"/api/v1/offers/{offer.Id}/files");
        var download = await client.GetJsonAsync<DownloadUrlResponse>($"/api/v1/files/{upload.FileId}/download-url");
        using var storage = new HttpClient();
        var content = await storage.GetByteArrayAsync(download.Url, Ct);
        var delete = await client.DeleteAsync(new Uri($"/api/v1/files/{upload.FileId}", UriKind.Relative), Ct);
        var afterDelete = await client.GetJsonAsync<List<FileResponse>>($"/api/v1/offers/{offer.Id}/files");

        Assert.Equal(HttpStatusCode.OK, confirm.StatusCode);
        var file = Assert.Single(files);
        Assert.Equal(FileStatus.Available, file.Status);
        Assert.Equal("application/pdf", file.ContentType);
        Assert.Equal(Convert.ToHexStringLower(SHA256.HashData(Pdf)), file.Sha256);
        Assert.Equal(Pdf, content);
        Assert.True(download.ExpiresAt <= DateTimeOffset.UtcNow.AddMinutes(6));
        Assert.Equal(HttpStatusCode.NoContent, delete.StatusCode);
        Assert.Empty(afterDelete);
    }

    [Fact]
    public async Task Content_that_does_not_match_the_declared_type_is_rejected()
    {
        var client = factory.CreateClientForNewUser();
        var offer = await CreateOfferAsync(client);
        var notAPdf = Encoding.UTF8.GetBytes("MZ this is actually an executable");

        var upload = await RequestUploadAsync(client, offer.Id, offer.Folders[0].Id, "cv.pdf", notAPdf);
        await PutBlobAsync(upload, notAPdf);
        var confirm = await client.PostJsonAsync<object?>($"/api/v1/files/{upload.FileId}/confirm", null);

        Assert.Equal(HttpStatusCode.BadRequest, confirm.StatusCode);
        Assert.Equal("file_content_invalid", (await confirm.ReadProblemAsync()).Code);
        Assert.Empty(await client.GetJsonAsync<List<FileResponse>>($"/api/v1/offers/{offer.Id}/files"));
    }

    [Fact]
    public async Task Confirm_before_upload_reports_missing_content()
    {
        var client = factory.CreateClientForNewUser();
        var offer = await CreateOfferAsync(client);
        var upload = await RequestUploadAsync(client, offer.Id, offer.Folders[0].Id, "notes.txt", "hello"u8.ToArray());

        var confirm = await client.PostJsonAsync<object?>($"/api/v1/files/{upload.FileId}/confirm", null);

        Assert.Equal("file_not_uploaded", (await confirm.ReadProblemAsync()).Code);
    }

    [Theory]
    [InlineData("setup.exe", 100)]
    [InlineData("big.pdf", FileRules.MaxSizeBytes + 1)]
    [InlineData("../escape.pdf", 100)]
    public async Task Disallowed_files_are_rejected_before_upload(string fileName, long size)
    {
        var client = factory.CreateClientForNewUser();
        var offer = await CreateOfferAsync(client);

        var response = await client.PostJsonAsync(
            $"/api/v1/offers/{offer.Id}/files/upload-url",
            new RequestUploadRequest(offer.Folders[0].Id, fileName, size, new string('a', 64)));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Another_user_cannot_confirm_or_download_the_file()
    {
        var owner = factory.CreateClientForNewUser();
        var offer = await CreateOfferAsync(owner);
        var upload = await RequestUploadAsync(owner, offer.Id, offer.Folders[0].Id, "cv.pdf", Pdf);
        await PutBlobAsync(upload, Pdf);
        await owner.PostJsonAsync<object?>($"/api/v1/files/{upload.FileId}/confirm", null);
        var stranger = factory.CreateClientForNewUser();

        var confirm = await stranger.PostJsonAsync<object?>($"/api/v1/files/{upload.FileId}/confirm", null);
        var download = await stranger.GetAsync(new Uri($"/api/v1/files/{upload.FileId}/download-url", UriKind.Relative), Ct);
        var uploadToForeignOffer = await stranger.PostJsonAsync(
            $"/api/v1/offers/{offer.Id}/files/upload-url",
            new RequestUploadRequest(offer.Folders[0].Id, "x.pdf", 10, new string('a', 64)));

        Assert.Equal(HttpStatusCode.NotFound, confirm.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, download.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, uploadToForeignOffer.StatusCode);
    }

    [Fact]
    public async Task Upload_url_only_allows_writing_that_single_blob()
    {
        var client = factory.CreateClientForNewUser();
        var offer = await CreateOfferAsync(client);
        var upload = await RequestUploadAsync(client, offer.Id, offer.Folders[0].Id, "cv.pdf", Pdf);
        using var storage = new HttpClient();

        var read = await storage.GetAsync(upload.UploadUrl, Ct);
        var otherBlob = new UriBuilder(upload.UploadUrl) { Path = upload.UploadUrl.AbsolutePath + "-other" }.Uri;
        using var request = new HttpRequestMessage(HttpMethod.Put, otherBlob) { Content = new ByteArrayContent(Pdf) };
        request.Headers.Add("x-ms-blob-type", "BlockBlob");
        var writeElsewhere = await storage.SendAsync(request, Ct);

        Assert.False(read.IsSuccessStatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, writeElsewhere.StatusCode);
    }

    private static async Task<OfferDetails> CreateOfferAsync(HttpClient client) =>
        await (await client.PostJsonAsync("/api/v1/offers", new CreateOfferRequest(null, "Developer", "Acme"))).ReadJsonAsync<OfferDetails>();

    private static async Task<UploadUrlResponse> RequestUploadAsync(HttpClient client, Guid offerId, Guid folderId, string fileName, byte[] content)
    {
        var response = await client.PostJsonAsync(
            $"/api/v1/offers/{offerId}/files/upload-url",
            new RequestUploadRequest(folderId, fileName, content.Length, Convert.ToHexStringLower(SHA256.HashData(content)), ChangeSource.Web));
        response.EnsureSuccessStatusCode();
        return await response.ReadJsonAsync<UploadUrlResponse>();
    }

    private static async Task PutBlobAsync(UploadUrlResponse upload, byte[] content)
    {
        using var storage = new HttpClient();
        using var request = new HttpRequestMessage(HttpMethod.Put, upload.UploadUrl) { Content = new ByteArrayContent(content) };
        request.Headers.Add("x-ms-blob-type", upload.RequiredHeaders["x-ms-blob-type"]);
        request.Content.Headers.ContentType = MediaTypeHeaderValue.Parse(upload.RequiredHeaders["Content-Type"]);
        var response = await storage.SendAsync(request, Ct);
        response.EnsureSuccessStatusCode();
    }
}
