using Jmac.Desktop.Infrastructure.Local;

namespace Jmac.Desktop.Infrastructure.IntegrationTests;

/// <summary>What the desktop app and the local MCP server share in the data folder: the locks and the connection.</summary>
public sealed class SharedDataTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("jmac-shared-").FullName;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    [Fact]
    public async Task A_lock_is_held_by_one_opener_at_a_time_and_the_next_one_gets_it_when_released()
    {
        // Two openers of the same folder, as the desktop app and the server are.
        var app = new FileLocks(_folder);
        var server = new FileLocks(_folder);

        var held = await app.WriteAsync(Ct);
        var waiting = server.WriteAsync(Ct);
        await Task.Delay(TimeSpan.FromMilliseconds(300), Ct);
        Assert.False(waiting.IsCompleted);

        // The other lock is free meanwhile: a write never waits for a whole sync, only for another write.
        await using (await server.SyncAsync(Ct))
        {
            await held.DisposeAsync();
            await using var taken = await waiting.WaitAsync(TimeSpan.FromSeconds(5), Ct);
        }
    }

    [Fact]
    public async Task Waiting_for_a_lock_stops_when_cancelled()
    {
        var app = new FileLocks(_folder);
        await using var held = await app.SyncAsync(Ct);
        using var cancel = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        cancel.CancelAfter(TimeSpan.FromMilliseconds(200));

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => new FileLocks(_folder).SyncAsync(cancel.Token));
    }

    [Fact]
    public void The_connection_is_read_back_as_the_desktop_app_wrote_it_and_a_broken_one_is_none()
    {
        Assert.Null(SharedConnection.Read(_folder));

        var signIn = new MicrosoftSignInOptions { ClientId = "client", Authority = "https://contoso.ciamlogin.com/tenant/v2.0", Scopes = ["api://jmac/cv.readwrite"] };
        SharedConnection.From(new Uri("https://api.example.com/"), signIn).Save(_folder);

        var read = SharedConnection.Read(_folder)!;
        Assert.Equal(new Uri("https://api.example.com/"), read.ApiBaseUrl);
        var options = read.SignIn();
        Assert.True(options.IsConfigured);
        Assert.Equal(("client", "https://contoso.ciamlogin.com/tenant/v2.0", "http://localhost"), (options.ClientId, options.Authority, options.RedirectUri));
        Assert.Equal(["api://jmac/cv.readwrite"], options.Scopes);
        Assert.False(File.Exists(Path.Combine(_folder, SharedConnection.FileName + ".tmp")));

        File.WriteAllText(Path.Combine(_folder, SharedConnection.FileName), "{ not json");
        Assert.Null(SharedConnection.Read(_folder));
        File.WriteAllText(Path.Combine(_folder, SharedConnection.FileName), "{\"apiBaseUrl\":\"file:///C:/x\",\"scopes\":[],\"redirectUri\":\"http://localhost\"}");
        Assert.Null(SharedConnection.Read(_folder));
    }
}
