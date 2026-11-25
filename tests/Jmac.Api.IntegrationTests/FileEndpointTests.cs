using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using Jmac.Api.IntegrationTests.Infrastructure;
using Jmac.Modules.Offers.Domain;
using Jmac.Modules.Offers.Features;
using Jmac.SharedKernel.Files;

namespace Jmac.Api.IntegrationTests;

/// <summary>Upload and download through HMAC-signed URLs against <see cref="Jmac.Infrastructure.Files.LocalFileStorage"/>.</summary>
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
        await PutFileAsync(upload, Pdf);
        var confirm = await client.PostJsonAsync<object?>($"/api/v1/files/{upload.FileId}/confirm", null);
        var files = await client.GetJsonAsync<List<FileResponse>>($"/api/v1/offers/{offer.Id}/files");
        var download = await client.GetJsonAsync<DownloadUrlResponse>($"/api/v1/files/{upload.FileId}/download-url");
        using var storage = factory.CreateClient();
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
        await PutFileAsync(upload, notAPdf);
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
        await PutFileAsync(upload, Pdf);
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
    public async Task Upload_url_only_allows_writing_that_single_object()
    {
        var client = factory.CreateClientForNewUser();
        var offer = await CreateOfferAsync(client);
        var upload = await RequestUploadAsync(client, offer.Id, offer.Folders[0].Id, "cv.pdf", Pdf);
        using var storage = factory.CreateClient();

        var read = await storage.GetAsync(upload.UploadUrl, Ct);
        var otherObject = new UriBuilder(upload.UploadUrl) { Path = upload.UploadUrl.AbsolutePath + "-other" }.Uri;
        using var request = new HttpRequestMessage(HttpMethod.Put, otherObject) { Content = new ByteArrayContent(Pdf) };
        request.Content.Headers.ContentType = MediaTypeHeaderValue.Parse(upload.RequiredHeaders["Content-Type"]);
        var writeElsewhere = await storage.SendAsync(request, Ct);

        Assert.False(read.IsSuccessStatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, writeElsewhere.StatusCode);
    }

    [Fact]
    public async Task Renaming_validates_the_name_and_moving_keeps_the_offer()
    {
        var client = factory.CreateClientForNewUser();
        var offer = await CreateOfferAsync(client);
        var fileId = await UploadAsync(client, offer.Id, offer.Folders[0].Id, "cv.pdf");

        var traversal = await client.PutJsonAsync($"/api/v1/files/{fileId}", new UpdateFileRequest("../../evil.pdf", null));
        var reserved = await client.PutJsonAsync($"/api/v1/files/{fileId}", new UpdateFileRequest("cv?.pdf", null));
        var otherType = await client.PutJsonAsync($"/api/v1/files/{fileId}", new UpdateFileRequest("cv.exe", null));
        var moved = await client.PutJsonAsync($"/api/v1/files/{fileId}", new UpdateFileRequest("CV Jan.pdf", offer.Folders[2].Id));

        Assert.Equal(HttpStatusCode.BadRequest, traversal.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, reserved.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, otherType.StatusCode);
        var file = await moved.ReadJsonAsync<FileResponse>();
        Assert.Equal("CV Jan.pdf", file.FileName);
        Assert.Equal(offer.Folders[2].Id, file.FolderId);
    }

    [Fact]
    public async Task Empty_or_shorter_upload_is_rejected_on_confirm()
    {
        var client = factory.CreateClientForNewUser();
        var offer = await CreateOfferAsync(client);

        var empty = await RequestUploadAsync(client, offer.Id, offer.Folders[0].Id, "empty.pdf", Pdf);
        await PutFileAsync(empty, []);
        var emptyConfirm = await client.PostJsonAsync<object?>($"/api/v1/files/{empty.FileId}/confirm", null);

        var shorter = await RequestUploadAsync(client, offer.Id, offer.Folders[0].Id, "short.pdf", Pdf);
        await PutFileAsync(shorter, Pdf[..10]);
        var shorterConfirm = await client.PostJsonAsync<object?>($"/api/v1/files/{shorter.FileId}/confirm", null);

        Assert.Equal("file_content_invalid", (await emptyConfirm.ReadProblemAsync()).Code);
        Assert.Equal("file_content_invalid", (await shorterConfirm.ReadProblemAsync()).Code);
    }

    [Fact]
    public async Task Deleting_a_folder_or_an_offer_removes_file_content()
    {
        var client = factory.CreateClientForNewUser();
        var offer = await CreateOfferAsync(client);
        var inFolder = await UploadAsync(client, offer.Id, offer.Folders[1].Id, "task.pdf");
        var inOffer = await UploadAsync(client, offer.Id, offer.Folders[0].Id, "cv.pdf");
        var folderFile = await client.GetJsonAsync<DownloadUrlResponse>($"/api/v1/files/{inFolder}/download-url");
        var offerFile = await client.GetJsonAsync<DownloadUrlResponse>($"/api/v1/files/{inOffer}/download-url");

        await client.DeleteAsync(new Uri($"/api/v1/folders/{offer.Folders[1].Id}", UriKind.Relative), Ct);
        await client.DeleteAsync(new Uri($"/api/v1/offers/{offer.Id}", UriKind.Relative), Ct);

        using var storage = factory.CreateClient();
        Assert.Equal(HttpStatusCode.NotFound, (await storage.GetAsync(folderFile.Url, Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await storage.GetAsync(offerFile.Url, Ct)).StatusCode);
    }

    private async Task<Guid> UploadAsync(HttpClient client, Guid offerId, Guid folderId, string fileName)
    {
        var upload = await RequestUploadAsync(client, offerId, folderId, fileName, Pdf);
        await PutFileAsync(upload, Pdf);
        (await client.PostJsonAsync<object?>($"/api/v1/files/{upload.FileId}/confirm", null)).EnsureSuccessStatusCode();
        return upload.FileId;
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

    private async Task PutFileAsync(UploadUrlResponse upload, byte[] content)
    {
        using var storage = factory.CreateClient();
        using var request = new HttpRequestMessage(HttpMethod.Put, upload.UploadUrl) { Content = new ByteArrayContent(content) };
        foreach (var (name, value) in upload.RequiredHeaders)
        {
            if (string.Equals(name, "Content-Type", StringComparison.OrdinalIgnoreCase))
            {
                request.Content.Headers.ContentType = MediaTypeHeaderValue.Parse(value);
            }
            else
            {
                request.Headers.Add(name, value);
            }
        }

        var response = await storage.SendAsync(request, Ct);
        response.EnsureSuccessStatusCode();
    }
}
