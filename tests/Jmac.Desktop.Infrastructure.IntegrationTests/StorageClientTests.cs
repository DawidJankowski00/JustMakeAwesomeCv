using System.Net;
using System.Text;
using Jmac.Desktop.Core.Files;
using Jmac.Desktop.Core.Users;
using Jmac.Desktop.Infrastructure.Api;

namespace Jmac.Desktop.Infrastructure.IntegrationTests;

/// <summary>The file content going to and from storage links, against a stub storage.</summary>
public sealed class StorageClientTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("jmac-storage-").FullName;
    private readonly StubStorage _storage = new();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    private FilesClient Client() => new(new StubFilesApi(), new StubFactory(_storage));

    [Fact]
    public async Task Uploads_with_the_required_headers_and_never_sends_the_access_token_to_storage()
    {
        var path = Path.Combine(_folder, "CV.pdf");
        await File.WriteAllTextAsync(path, "%PDF-1.7", Ct);

        await Client().UploadAsync(Guid.NewGuid(), Guid.NewGuid(), path, "CV.pdf", new string('a', 64), Ct);

        var request = Assert.Single(_storage.Requests);
        Assert.Equal(HttpMethod.Put, request.Method);
        Assert.Null(request.Headers.Authorization);
        Assert.Equal("BlockBlob", request.Headers.GetValues("x-ms-blob-type").Single());
        Assert.Equal("application/pdf", request.ContentType);
        Assert.Equal("%PDF-1.7", request.Body);
    }

    [Fact]
    public async Task Never_keeps_a_download_whose_content_does_not_match()
    {
        _storage.Answer = "something else";
        var target = Path.Combine(_folder, "CV.pdf");
        var file = new OfferFile(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), "CV.pdf", 8, new string('0', 64));

        await Assert.ThrowsAsync<ApiUnavailableException>(() => Client().DownloadAsync(file, target, Ct));

        Assert.Empty(Directory.EnumerateFileSystemEntries(_folder));
    }

    [Fact]
    public async Task Reports_a_storage_error_as_an_unavailable_server()
    {
        _storage.Status = HttpStatusCode.Forbidden;
        var path = Path.Combine(_folder, "CV.pdf");
        await File.WriteAllTextAsync(path, "%PDF-1.7", Ct);

        await Assert.ThrowsAsync<ApiUnavailableException>(() => Client().UploadAsync(Guid.NewGuid(), Guid.NewGuid(), path, "CV.pdf", new string('a', 64), Ct));
    }

    private sealed record Seen(HttpMethod Method, System.Net.Http.Headers.HttpRequestHeaders Headers, string? ContentType, string? Body);

    private sealed class StubStorage : HttpMessageHandler
    {
        public List<Seen> Requests { get; } = [];

        public string Answer { get; set; } = string.Empty;

        public HttpStatusCode Status { get; set; } = HttpStatusCode.Created;

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var body = request.Content is null ? null : await request.Content.ReadAsStringAsync(cancellationToken);
            Requests.Add(new Seen(request.Method, request.Headers, request.Content?.Headers.ContentType?.MediaType, body));
            return new HttpResponseMessage(Status) { Content = new StringContent(Answer, Encoding.UTF8), RequestMessage = request };
        }
    }

    private sealed class StubFactory(HttpMessageHandler storage) : IHttpClientFactory
    {
        public HttpClient CreateClient(string name)
        {
            Assert.Equal(FilesClient.StorageClient, name);
            return new HttpClient(storage, disposeHandler: false);
        }
    }

    /// <summary>The API's answers (the API itself is tested against the real one).</summary>
    private sealed class StubFilesApi : IFilesApi
    {
        public Task<UploadUrlDto> RequestUploadAsync(Guid offerId, RequestUploadDto request, string idempotencyKey, CancellationToken cancellationToken) =>
            Task.FromResult(new UploadUrlDto(
                Guid.NewGuid(),
                new Uri("https://storage.test/files/1?sig=secret"),
                DateTimeOffset.UtcNow.AddMinutes(5),
                new Dictionary<string, string>(StringComparer.Ordinal) { ["x-ms-blob-type"] = "BlockBlob", ["Content-Type"] = "application/pdf" }));

        public Task<FileDto> ConfirmAsync(Guid id, CancellationToken cancellationToken) =>
            Task.FromResult(new FileDto(id, Guid.NewGuid(), Guid.NewGuid(), "CV.pdf", "application/pdf", 8, new string('a', 64), "Available"));

        public Task<DownloadUrlDto> GetDownloadUrlAsync(Guid id, CancellationToken cancellationToken) =>
            Task.FromResult(new DownloadUrlDto(new Uri("https://storage.test/files/1?sig=secret"), DateTimeOffset.UtcNow.AddMinutes(5)));

        public Task DeleteAsync(Guid id, string idempotencyKey, CancellationToken cancellationToken) => Task.CompletedTask;

        public Task<OfferFoldersDto> GetOfferFoldersAsync(Guid offerId, CancellationToken cancellationToken) =>
            Task.FromResult(new OfferFoldersDto([]));

        public Task<List<FileDto>> ListFilesAsync(Guid offerId, CancellationToken cancellationToken) => Task.FromResult(new List<FileDto>());

        public Task<FolderDto> CreateFolderAsync(Guid offerId, CreateFolderDto request, string idempotencyKey, CancellationToken cancellationToken) =>
            Task.FromResult(new FolderDto(Guid.CreateVersion7(), null, request.Name, FolderKind.Custom, 10));
    }
}
