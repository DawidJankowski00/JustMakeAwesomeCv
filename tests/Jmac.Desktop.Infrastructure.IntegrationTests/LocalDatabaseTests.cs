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
