using Jmac.Desktop.Core.Settings;
using Jmac.Desktop.Infrastructure.Local;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Jmac.Desktop.Infrastructure.IntegrationTests;

/// <summary>The local SQLite database: a real file in a temporary folder, created by the migrations.</summary>
public sealed class LocalDatabaseTests : IAsyncLifetime
{
    private readonly string _folder = Directory.CreateTempSubdirectory("jmac-desktop-").FullName;
    private ServiceProvider _services = null!;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        _services = new ServiceCollection()
            .AddDesktopInfrastructure(new DesktopOptions { DataDirectory = _folder, ApiBaseUrl = new Uri("https://api.example.com/"), DefaultWorkingFolder = Path.Combine(_folder, "work") })
            .BuildServiceProvider();
        await _services.MigrateLocalDatabaseAsync(Ct);
    }

    public async ValueTask DisposeAsync()
    {
        await _services.DisposeAsync();
        SqliteConnection.ClearAllPools();
        Directory.Delete(_folder, recursive: true);
    }

    [Fact]
    public async Task Creates_the_database_file_with_every_migration_applied()
    {
        await using var db = await _services.GetRequiredService<IDbContextFactory<LocalDbContext>>().CreateDbContextAsync(Ct);

        Assert.True(File.Exists(Path.Combine(_folder, DesktopInfrastructure.DatabaseFileName)));
        Assert.Empty(await db.Database.GetPendingMigrationsAsync(Ct));
        Assert.Equal(db.Database.GetMigrations(), await db.Database.GetAppliedMigrationsAsync(Ct));
    }

    [Fact]
    public async Task A_waiting_change_of_a_newer_version_neither_breaks_the_queue_nor_is_read()
    {
        var queue = _services.GetRequiredService<Jmac.Desktop.Core.Sync.IPendingChanges>();
        var now = DateTimeOffset.UtcNow;
        var newer = new Jmac.Desktop.Core.Sync.PendingChange(Guid.CreateVersion7(), Jmac.Desktop.Core.Sync.PendingKind.ChangeStage, Guid.CreateVersion7(), null, Jmac.Desktop.Core.Offers.StageId.Applied, Guid.CreateVersion7(), now);
        var note = new Jmac.Desktop.Core.Sync.PendingChange(Guid.CreateVersion7(), Jmac.Desktop.Core.Sync.PendingKind.AppendNote, Guid.CreateVersion7(), null, null, Guid.CreateVersion7(), now, "A note");
        await queue.AddAsync(newer, Ct);
        await queue.AddAsync(note, Ct);

        // A later version wrote a kind this one does not know.
        await using (var db = await _services.GetRequiredService<IDbContextFactory<LocalDbContext>>().CreateDbContextAsync(Ct))
        {
            await db.Database.ExecuteSqlRawAsync("UPDATE PendingChanges SET Kind = 'SetReminder' WHERE Sequence = (SELECT MIN(Sequence) FROM PendingChanges)", Ct);
        }

        Assert.Equal([note], await queue.GetAsync(Ct));
        Assert.Equal(Jmac.Desktop.Core.Sync.PendingKind.Unknown, PendingChangeStore.KindOf("7"));
        Assert.Equal(Jmac.Desktop.Core.Sync.PendingKind.Unknown, PendingChangeStore.KindOf("appendnote"));

        // Clearing the local copy (signing out) removes it too.
        await queue.ClearAsync(Ct);
        await using var after = await _services.GetRequiredService<IDbContextFactory<LocalDbContext>>().CreateDbContextAsync(Ct);
        Assert.Equal(0, await after.Database.SqlQueryRaw<int>("SELECT COUNT(*) AS Value FROM PendingChanges").SingleAsync(Ct));
    }

    [Fact]
    public void A_sign_in_that_cannot_get_a_token_is_an_expired_session_or_an_unreachable_service_never_a_raw_failure()
    {
        Assert.IsType<Jmac.Desktop.Core.Users.SessionExpiredException>(
            Jmac.Desktop.Infrastructure.Api.ApiFailures.Classify(new Microsoft.Identity.Client.MsalUiRequiredException("invalid_grant", "Sign in again."), Ct));
        Assert.IsType<Jmac.Desktop.Core.Users.ApiUnavailableException>(
            Jmac.Desktop.Infrastructure.Api.ApiFailures.Classify(new Microsoft.Identity.Client.MsalServiceException("service_not_available", "Offline."), Ct));
        Assert.IsType<Jmac.Desktop.Core.Users.ApiUnavailableException>(
            Jmac.Desktop.Infrastructure.Api.ApiFailures.Classify(new Microsoft.Identity.Client.MsalClientException("unknown_error", "The cache could not be read."), Ct));
    }

    [Fact]
    public async Task Migrating_again_changes_nothing()
    {
        var store = _services.GetRequiredService<ISettingsStore>();
        await store.SetAsync("app.theme", "Dark", Ct);

        await _services.MigrateLocalDatabaseAsync(Ct);

        Assert.Equal("Dark", await store.GetAsync("app.theme", Ct));
    }

    [Fact]
    public async Task Keeps_settings_across_restarts_of_the_app()
    {
        var settings = _services.GetRequiredService<SettingsService>();
        await settings.SaveAsync(new AppSettings(AppTheme.Dark, AppLanguage.Polish, new Uri("http://localhost:5180/"), Path.Combine(_folder, "elsewhere"), new Uri("https://app.example.com/")), Ct);

        // A new container on the same folder: the app started again.
        await using var restarted = new ServiceCollection()
            .AddDesktopInfrastructure(new DesktopOptions { DataDirectory = _folder, ApiBaseUrl = new Uri("https://api.example.com/"), DefaultWorkingFolder = Path.Combine(_folder, "work") })
            .BuildServiceProvider();
        await restarted.MigrateLocalDatabaseAsync(Ct);

        Assert.Equal(
            new AppSettings(AppTheme.Dark, AppLanguage.Polish, new Uri("http://localhost:5180/"), Path.Combine(_folder, "elsewhere"), new Uri("https://app.example.com/")),
            await restarted.GetRequiredService<SettingsService>().LoadAsync(Ct));
    }

    [Fact]
    public async Task Removes_a_setting_set_to_nothing()
    {
        var store = _services.GetRequiredService<ISettingsStore>();
        await store.SetAsync("api.baseUrl", "http://localhost:5180/", Ct);
        await store.SetAsync("api.baseUrl", "http://localhost:5181/", Ct);
        Assert.Equal("http://localhost:5181/", await store.GetAsync("api.baseUrl", Ct));

        await store.SetAsync("api.baseUrl", null, Ct);

        Assert.Null(await store.GetAsync("api.baseUrl", Ct));
    }
}
