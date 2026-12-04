using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Jmac.Desktop.Core.Updates;
using Jmac.Desktop.Infrastructure.Updates;
using Microsoft.Extensions.Logging.Abstractions;
using Velopack.Locators;
using Velopack.Sources;

namespace Jmac.Desktop.Infrastructure.IntegrationTests;

/// <summary>
/// The app's updates against a real Velopack release feed in a folder (the format the release build publishes) and an
/// installed app described by Velopack's test locator.
/// </summary>
public sealed class UpdateTests : IDisposable
{
    private const string AppId = "JustMakeAwsomeCv";

    private readonly string _root = Directory.CreateTempSubdirectory("jmac-updates-").FullName;
    private readonly string _feed;
    private readonly string _packages;

    public UpdateTests()
    {
        _feed = Directory.CreateDirectory(Path.Combine(_root, "feed")).FullName;
        _packages = Directory.CreateDirectory(Path.Combine(_root, "packages")).FullName;
    }

    public void Dispose() => Directory.Delete(_root, recursive: true);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private VelopackUpdates Installed(string version, IUpdateSource? source) =>
        new(source, new TestVelopackLocator(AppId, version, _packages, logger: null), NullLogger.Instance);

    [Fact]
    public async Task Finds_and_downloads_a_newer_version_and_keeps_it_for_the_next_start()
    {
        Publish(("1.0.0", Package("1.0.0")), ("1.1.0", Package("1.1.0")));
        var updates = Installed("1.0.0", new SimpleFileSource(new DirectoryInfo(_feed)));
        Assert.True(updates.IsInstalled);
        Assert.True(updates.HasSource);
        Assert.Equal("1.0.0", updates.CurrentVersion);
        Assert.Null(updates.Downloaded);

        var update = await updates.CheckAsync(Ct);
        Assert.Equal(new AvailableUpdate("1.1.0"), update);

        var reported = new List<int>();
        await updates.DownloadAsync(update!, new SynchronousProgress(reported.Add), Ct);

        Assert.True(File.Exists(Path.Combine(_packages, $"{AppId}-1.1.0-full.nupkg")));
        Assert.NotEmpty(reported);
        Assert.Equal(100, reported[^1]);
        // Velopack applies it when the app starts next; the page offers a restart meanwhile.
        Assert.Equal(new AvailableUpdate("1.1.0"), updates.Downloaded);
        Assert.Equal(new AvailableUpdate("1.1.0"), Installed("1.0.0", new SimpleFileSource(new DirectoryInfo(_feed))).Downloaded);
    }

    [Fact]
    public async Task The_latest_version_has_nothing_to_download()
    {
        Publish(("1.0.0", Package("1.0.0")));

        Assert.Null(await Installed("1.0.0", new SimpleFileSource(new DirectoryInfo(_feed))).CheckAsync(Ct));
        Assert.Null(await Installed("1.2.0", new SimpleFileSource(new DirectoryInfo(_feed))).CheckAsync(Ct));
    }

    [Fact]
    public async Task A_package_that_does_not_match_the_feed_is_refused_and_not_kept()
    {
        var package = Package("1.1.0");
        Publish(("1.1.0", package));
        // Changed after it was published (a broken or replaced download).
        await File.AppendAllTextAsync(package, "tampered", Ct);
        var updates = Installed("1.0.0", new SimpleFileSource(new DirectoryInfo(_feed)));

        var update = await updates.CheckAsync(Ct);
        await Assert.ThrowsAnyAsync<Exception>(() => updates.DownloadAsync(update!, null, Ct));

        Assert.Null(updates.Downloaded);
        Assert.False(File.Exists(Path.Combine(_packages, $"{AppId}-1.1.0-full.nupkg")));
    }

    [Fact]
    public async Task A_broken_feed_fails_the_check_and_an_empty_one_has_nothing_new()
    {
        foreach (var channel in new[] { "win", "osx", "linux" })
        {
            await File.WriteAllTextAsync(Path.Combine(_feed, $"releases.{channel}.json"), "<html>not a feed</html>", Ct);
        }

        await Assert.ThrowsAnyAsync<Exception>(() => Installed("1.0.0", new SimpleFileSource(new DirectoryInfo(_feed))).CheckAsync(Ct));

        // A source without releases yet (no folder or no feed of this system): nothing to download.
        Assert.Null(await Installed("1.0.0", new SimpleFileSource(new DirectoryInfo(Path.Combine(_root, "missing")))).CheckAsync(Ct));
    }

    [Fact]
    public async Task A_cancelled_download_keeps_nothing()
    {
        Publish(("1.1.0", Package("1.1.0")));
        var updates = Installed("1.0.0", new SimpleFileSource(new DirectoryInfo(_feed)));
        var update = await updates.CheckAsync(Ct);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => updates.DownloadAsync(update!, null, new CancellationToken(canceled: true)));

        Assert.Null(updates.Downloaded);
        Assert.False(File.Exists(Path.Combine(_packages, $"{AppId}-1.1.0-full.nupkg")));
    }

    [Fact]
    public async Task A_restart_applies_only_the_downloaded_version()
    {
        // Nothing downloaded (or removed since): never handed to Velopack, which would restart into whatever it finds.
        var updates = Installed("1.0.0", new SimpleFileSource(new DirectoryInfo(_feed)));

        await Assert.ThrowsAsync<InvalidOperationException>(() => updates.ApplyAndRestartAsync(new AvailableUpdate("1.1.0"), Ct));
    }

    [Fact]
    public async Task Only_a_checked_version_is_downloaded()
    {
        Publish(("1.1.0", Package("1.1.0")));
        var updates = Installed("1.0.0", new SimpleFileSource(new DirectoryInfo(_feed)));

        await Assert.ThrowsAsync<InvalidOperationException>(() => updates.DownloadAsync(new AvailableUpdate("1.1.0"), null, Ct));
        await updates.CheckAsync(Ct);
        await Assert.ThrowsAsync<InvalidOperationException>(() => updates.DownloadAsync(new AvailableUpdate("9.0.0"), null, Ct));
    }

    [Fact]
    public async Task An_installed_build_without_an_update_address_says_so_and_never_checks()
    {
        var updates = Installed("1.0.0", source: null);

        Assert.True(updates.IsInstalled);
        Assert.False(updates.HasSource);
        Assert.Equal("1.0.0", updates.CurrentVersion);
        await Assert.ThrowsAsync<InvalidOperationException>(() => updates.CheckAsync(Ct));
    }

    [Fact]
    public async Task A_build_not_run_by_the_installer_is_not_installed()
    {
        // The test host, like a build run from the IDE: no Velopack installation around it.
        var updates = new VelopackUpdates(new SimpleFileSource(new DirectoryInfo(_feed)), locator: null, NullLogger.Instance);

        Assert.False(updates.IsInstalled);
        Assert.Null(updates.CurrentVersion);
        Assert.Null(updates.Downloaded);
        await Assert.ThrowsAsync<InvalidOperationException>(() => updates.CheckAsync(Ct));
    }

    [Theory]
    [InlineData("https://github.com/owner/releases", typeof(GithubSource))]
    [InlineData("https://github.com/owner/releases/", typeof(GithubSource))]
    [InlineData("https://updates.example.com/desktop/", typeof(SimpleWebSource))]
    [InlineData("https://github.com/owner", null)]
    [InlineData("https://github.com/owner/releases/tree/main", null)]
    [InlineData("http://updates.example.com/desktop/", null)]
    [InlineData("https://updates.example.com/desktop/?token=secret", null)]
    [InlineData("https://user:secret@updates.example.com/", null)]
    [InlineData("ftp://updates.example.com/", null)]
    [InlineData(@"\\server\share\releases", null)]
    [InlineData("file://server/share/releases", null)]
    [InlineData("releases", null)]
    [InlineData(" ", null)]
    [InlineData(null, null)]
    public void Reads_the_update_address_of_the_build(string? address, Type? expected) =>
        Assert.Equal(expected, UpdateSources.Create(address)?.GetType());

    [Fact]
    public void A_local_folder_is_a_source_for_testing_an_update() =>
        Assert.Equal(_feed, Assert.IsType<SimpleFileSource>(UpdateSources.Create(_feed)).BaseDirectory.FullName);

    /// <summary>
    /// Every build of the app (the release script only replaces it for a test feed) reads its updates from the public
    /// releases repository (never from pre-releases).
    /// </summary>
    [Fact]
    public void The_app_reads_its_updates_from_the_public_releases_repository()
    {
        var root = new DirectoryInfo(AppContext.BaseDirectory);
        while (root is not null && !File.Exists(Path.Combine(root.FullName, "JustMakeAwsomeCv.slnx")))
        {
            root = root.Parent;
        }

        Assert.NotNull(root);
        using var settings = JsonDocument.Parse(File.ReadAllText(Path.Combine(root.FullName, "src", "desktop", "Jmac.Desktop", "appsettings.json")));
        var source = Assert.IsType<GithubSource>(UpdateSources.Create(settings.RootElement.GetProperty("updateUrl").GetString()));

        Assert.Equal("https://github.com/DawidJankowski00/JustMakeAwsomeCv-releases", source.RepoUri.ToString().TrimEnd('/'));
        Assert.False(source.Prerelease);
    }

    /// <summary>A full package as vpk makes it: a zip with the manifest and the app's files.</summary>
    private string Package(string version)
    {
        var path = Path.Combine(_feed, $"{AppId}-{version}-full.nupkg");
        using (var zip = ZipFile.Open(path, ZipArchiveMode.Create))
        {
            Write(zip, $"{AppId}.nuspec", $"""
                <?xml version="1.0" encoding="utf-8"?>
                <package xmlns="http://schemas.microsoft.com/packaging/2010/07/nuspec.xsd">
                  <metadata>
                    <id>{AppId}</id>
                    <version>{version}</version>
                    <title>{AppId}</title>
                    <authors>{AppId}</authors>
                    <description>{AppId}</description>
                    <mainExe>Jmac.Desktop.exe</mainExe>
                  </metadata>
                </package>
                """);
            Write(zip, "lib/app/Jmac.Desktop.exe", $"app {version}");
        }

        return path;

        static void Write(ZipArchive zip, string name, string content)
        {
            using var writer = new StreamWriter(zip.CreateEntry(name).Open(), Encoding.UTF8);
            writer.Write(content);
        }
    }

    /// <summary>The feed of every channel (the default channel depends on the system the tests run on).</summary>
    private void Publish(params (string Version, string Path)[] packages)
    {
        var assets = packages.Select(package =>
        {
            var bytes = File.ReadAllBytes(package.Path);
            return new
            {
                PackageId = AppId,
                package.Version,
                Type = "Full",
                FileName = Path.GetFileName(package.Path),
#pragma warning disable CA5350 // The feed format has a SHA-1 field; vpk writes both hashes.
                SHA1 = Convert.ToHexString(SHA1.HashData(bytes)),
#pragma warning restore CA5350
                SHA256 = Convert.ToHexString(SHA256.HashData(bytes)),
                Size = bytes.LongLength,
            };
        });
        var feed = JsonSerializer.Serialize(new { Assets = assets });
        foreach (var channel in new[] { "win", "osx", "linux" })
        {
            File.WriteAllText(Path.Combine(_feed, $"releases.{channel}.json"), feed);
        }
    }

    private sealed class SynchronousProgress(Action<int> report) : IProgress<int>
    {
        public void Report(int value) => report(value);
    }
}
