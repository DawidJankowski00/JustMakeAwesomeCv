using System.IO.Compression;
using System.Text.Json;
using Jmac.Desktop.Infrastructure.Mcp;

namespace Jmac.Desktop.Infrastructure.IntegrationTests;

/// <summary>The MCP server that comes with the app, installed outside the app's version folder, and its Claude Desktop extension.</summary>
public sealed class McpServerSetupTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("jmac-mcp-setup-").FullName;
    private readonly McpServerSetup _setup;

    public McpServerSetupTests()
    {
        Directory.CreateDirectory(AppFolder);
        _setup = new McpServerSetup(new DesktopOptions { DataDirectory = DataFolder, McpServerDirectory = AppFolder });
    }

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    /// <summary>The app's own folder (replaced by every update).</summary>
    private string AppFolder => Path.Combine(_root, "app", "mcp");

    private string DataFolder => Path.Combine(_root, "data");

    private string Shipped => Path.Combine(AppFolder, McpServerSetup.ExecutableName);

    public void Dispose()
    {
        _setup.Dispose();
        Directory.Delete(_root, recursive: true);
    }

    private void Ship(string content, DateTime written)
    {
        File.WriteAllText(Shipped, content);
        File.SetLastWriteTimeUtc(Shipped, written);
    }

    [Fact]
    public void The_usual_data_folder_is_not_written_into_claudes_settings()
    {
        // The server finds it by itself, also after the app has moved it. Nothing is installed here: only the manifest is made.
        Ship("version 1", DateTime.UtcNow);
        using var setup = new McpServerSetup(new DesktopOptions { DataDirectory = DesktopPaths.CurrentDataDirectory(), McpServerDirectory = AppFolder });

        Assert.Equal(["--extension"], setup.Manifest(Shipped)["server"]!["mcp_config"]!["args"]!.AsArray().Select(a => a!.GetValue<string>()));
    }

    [Fact]
    public async Task Installs_the_server_in_the_data_folder_and_replaces_it_only_when_the_app_brings_another()
    {
        Assert.Null(await _setup.InstallAsync(Ct));

        var first = new DateTime(2026, 11, 1, 10, 0, 0, DateTimeKind.Utc);
        Ship("version 1", first);
        var installed = await _setup.InstallAsync(Ct);

        Assert.Equal(Path.Combine(DataFolder, "mcp", McpServerSetup.ExecutableName), installed!.ExecutablePath);
        Assert.Equal(DataFolder, installed.DataDirectory);
        Assert.False(installed.UpdateWaiting);
        Assert.Equal("version 1", await File.ReadAllTextAsync(installed.ExecutablePath, Ct));

        // The same server again (the same length and time): nothing is copied, so a marked copy stays as it is.
        await File.WriteAllTextAsync(installed.ExecutablePath, "VERSION 1", Ct);
        File.SetLastWriteTimeUtc(installed.ExecutablePath, first);
        await _setup.InstallAsync(Ct);
        Assert.Equal("VERSION 1", await File.ReadAllTextAsync(installed.ExecutablePath, Ct));
        Assert.False(File.Exists(installed.ExecutablePath + ".old"));

        Ship("version 2", first.AddDays(1));
        await _setup.InstallAsync(Ct);
        Assert.Equal("version 2", await File.ReadAllTextAsync(installed.ExecutablePath, Ct));
        Assert.Empty(Directory.GetFiles(Path.GetDirectoryName(installed.ExecutablePath)!, "*.new"));
    }

    [Fact]
    public async Task A_server_claude_is_running_is_moved_aside_and_the_new_one_is_used_the_next_time()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Windows keeps a running program from being replaced; other systems never do.");
        File.Copy(Path.Combine(Environment.SystemDirectory, "PING.EXE"), Shipped);
        File.SetLastWriteTimeUtc(Shipped, new DateTime(2026, 11, 1, 10, 0, 0, DateTimeKind.Utc));
        var installed = (await _setup.InstallAsync(Ct))!.ExecutablePath;

        using var running = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(installed, "-n 30 127.0.0.1")
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
        })!;
        try
        {
            Ship("version 2", new DateTime(2026, 11, 2, 10, 0, 0, DateTimeKind.Utc));
            var next = await _setup.InstallAsync(Ct);

            Assert.False(next!.UpdateWaiting);
            Assert.Equal("version 2", await File.ReadAllTextAsync(installed, Ct));
            Assert.True(File.Exists(installed + ".old"));
        }
        finally
        {
            running.Kill();
            await running.WaitForExitAsync(Ct);
        }

        // A later start removes the old program once nothing runs it (Windows frees it shortly after the process ends).
        for (var attempt = 0; attempt < 50 && File.Exists(installed + ".old"); attempt++)
        {
            await Task.Delay(100, Ct);
            await _setup.InstallAsync(Ct);
        }

        Assert.False(File.Exists(installed + ".old"));
    }

    [Fact]
    public async Task A_server_that_cannot_be_moved_aside_stays_until_the_next_try()
    {
        // Only Windows lets an open file refuse a rename; elsewhere the server is always replaced (a lock there is advisory).
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Only Windows keeps an open file from being renamed.");
        Ship("version 1", new DateTime(2026, 11, 1, 10, 0, 0, DateTimeKind.Utc));
        var installed = (await _setup.InstallAsync(Ct))!.ExecutablePath;
        Ship("version 2", new DateTime(2026, 11, 2, 10, 0, 0, DateTimeKind.Utc));

        McpServerSetupTestsHelper.Hold(installed, out var held);
        using (held)
        {
            var waiting = await _setup.InstallAsync(Ct);

            Assert.True(waiting!.UpdateWaiting);
            Assert.Equal(installed, waiting.ExecutablePath);
        }

        Assert.Equal("version 1", await File.ReadAllTextAsync(installed, Ct));
        var next = await _setup.InstallAsync(Ct);
        Assert.False(next!.UpdateWaiting);
        Assert.Equal("version 2", await File.ReadAllTextAsync(installed, Ct));
    }

    [Fact]
    public async Task Installs_started_at_once_wait_for_each_other_and_all_find_the_server()
    {
        // Large enough that a copy takes a while (the start installs in the background while the settings open).
        await File.WriteAllBytesAsync(Shipped, new byte[32 * 1024 * 1024], Ct);

        var installs = await Task.WhenAll(Enumerable.Range(0, 4).Select(_ => _setup.InstallAsync(Ct)));

        Assert.All(installs, install => Assert.False(install!.UpdateWaiting));
        Assert.Empty(Directory.GetFiles(Path.Combine(DataFolder, "mcp"), "*.new"));
    }

    [Fact]
    public async Task Two_copies_of_the_app_installing_at_once_never_spoil_each_others_copy()
    {
        await File.WriteAllBytesAsync(Shipped, new byte[32 * 1024 * 1024], Ct);
        using var other = new McpServerSetup(new DesktopOptions { DataDirectory = DataFolder, McpServerDirectory = AppFolder });

        // Each copy of the app has its own lock; they share only the folders.
        var installs = await Task.WhenAll(_setup.InstallAsync(Ct), other.InstallAsync(Ct), _setup.InstallAsync(Ct), other.InstallAsync(Ct));

        Assert.All(installs, Assert.NotNull);
        Assert.Equal(32 * 1024 * 1024, new FileInfo(installs[0]!.ExecutablePath).Length);
        Assert.Empty(Directory.GetFiles(Path.Combine(DataFolder, "mcp"), "*.new"));
    }

    [Fact]
    public async Task A_new_server_that_cannot_be_put_in_place_leaves_the_installed_one_where_claude_finds_it()
    {
        Ship("version 1", new DateTime(2026, 11, 1, 10, 0, 0, DateTimeKind.Utc));
        var installed = (await _setup.InstallAsync(Ct))!.ExecutablePath;
        Ship("version 2", new DateTime(2026, 11, 2, 10, 0, 0, DateTimeKind.Utc));

        // A virus scan holds the new program just as it should take the old one's place.
        using var failing = new McpServerSetup(new DesktopOptions { DataDirectory = DataFolder, McpServerDirectory = AppFolder })
        {
            PutInPlace = (_, _) => throw new IOException("The file is being scanned."),
        };
        var waiting = await failing.InstallAsync(Ct);

        Assert.True(waiting!.UpdateWaiting);
        Assert.Equal("version 1", await File.ReadAllTextAsync(installed, Ct));
        Assert.Empty(Directory.GetFiles(Path.Combine(DataFolder, "mcp"), "*.new"));
    }

    [Fact]
    public async Task A_bundle_left_half_written_never_blocks_the_next_one()
    {
        Ship("the server", new DateTime(2026, 11, 1, 10, 0, 0, DateTimeKind.Utc));
        Directory.CreateDirectory(Path.Combine(DataFolder, "mcp"));
        await File.WriteAllTextAsync(Path.Combine(DataFolder, "mcp", McpServerSetup.BundleFileName + ".tmp"), "cut off", Ct);

        Assert.NotNull(await _setup.CreateBundleAsync(Ct));
        Assert.NotNull(await _setup.CreateBundleAsync(Ct));
    }

    [Fact]
    public async Task The_claude_desktop_extension_holds_the_installed_server_and_where_the_apps_data_is()
    {
        Assert.Null(await _setup.CreateBundleAsync(Ct));
        Ship("the server", new DateTime(2026, 11, 1, 10, 0, 0, DateTimeKind.Utc));

        var bundle = await _setup.CreateBundleAsync(Ct);

        Assert.Equal(Path.Combine(DataFolder, "mcp", McpServerSetup.BundleFileName), bundle);
        await using var zip = await ZipFile.OpenReadAsync(bundle!, Ct);
        Assert.Equal(["manifest.json", $"server/{McpServerSetup.ExecutableName}"], zip.Entries.Select(e => e.FullName).Order());
        using (var packed = new StreamReader(await zip.GetEntry($"server/{McpServerSetup.ExecutableName}")!.OpenAsync(Ct)))
        {
            Assert.Equal("the server", await packed.ReadToEndAsync(Ct));
        }

        using var manifest = await JsonDocument.ParseAsync(await zip.GetEntry("manifest.json")!.OpenAsync(Ct), cancellationToken: Ct);
        var root = manifest.RootElement;
        Assert.Equal(McpServerSetup.ManifestVersion, root.GetProperty("manifest_version").GetString());
        Assert.Equal("jmac", root.GetProperty("name").GetString());
        Assert.Equal("1.0.0", root.GetProperty("version").GetString());
        var server = root.GetProperty("server");
        Assert.Equal("binary", server.GetProperty("type").GetString());
        Assert.Equal($"server/{McpServerSetup.ExecutableName}", server.GetProperty("entry_point").GetString());
        Assert.Equal($"${{__dirname}}/server/{McpServerSetup.ExecutableName}", server.GetProperty("mcp_config").GetProperty("command").GetString());
        Assert.Equal(["--extension", "--data-dir", DataFolder], server.GetProperty("mcp_config").GetProperty("args").EnumerateArray().Select(a => a.GetString()));
        Assert.Equal([OperatingSystem.IsWindows() ? "win32" : "darwin"], root.GetProperty("compatibility").GetProperty("platforms").EnumerateArray().Select(p => p.GetString()));
    }
}

/// <summary>Holds a file the way a stuck process would: no other opener, no rename.</summary>
internal static class McpServerSetupTestsHelper
{
    public static void Hold(string path, out FileStream held) =>
        held = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.None);
}
