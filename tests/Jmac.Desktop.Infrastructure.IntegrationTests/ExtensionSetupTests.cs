using Jmac.Desktop.Infrastructure.LocalApi;

namespace Jmac.Desktop.Infrastructure.IntegrationTests;

/// <summary>
/// Verifies that <see cref="ExtensionSetup"/> copies the bundled unpacked browser extension into
/// <c>&lt;data&gt;/extension</c>, skips work when unchanged, and updates/prunes stale files after an app update.
/// </summary>
public sealed class ExtensionSetupTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("jmac-ext-setup-").FullName;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Copies_unpacked_extension_skips_when_current_and_prunes_stale_files_on_update()
    {
        var source = Directory.CreateDirectory(Path.Combine(_root, "app", "extension")).FullName;
        var data = Directory.CreateDirectory(Path.Combine(_root, "data")).FullName;

        WriteFile(source, "manifest.json", """{"manifest_version":3,"name":"JMAC","version":"0.1.0"}""");
        WriteFile(source, Path.Combine("chunks", "old-chunk.js"), "console.log('old');");
        WriteFile(source, "popup.html", "<html>v1</html>");

        using var setup = new ExtensionSetup(new DesktopOptions
        {
            DataDirectory = data,
            ExtensionDirectory = source,
        });

        // 1. First install copies everything into <data>/extension.
        var first = await setup.InstallAsync(Ct);
        Assert.NotNull(first);
        Assert.True(first.Updated);
        Assert.Equal("0.1.0", first.Version);
        Assert.Equal(Path.Combine(data, "extension"), first.DirectoryPath);
        Assert.True(File.Exists(Path.Combine(first.DirectoryPath, "manifest.json")));
        Assert.True(File.Exists(Path.Combine(first.DirectoryPath, "chunks", "old-chunk.js")));
        Assert.Equal("<html>v1</html>", await File.ReadAllTextAsync(Path.Combine(first.DirectoryPath, "popup.html"), Ct));

        // 2. Second call with unchanged files is a no-op (Updated = false).
        var second = await setup.InstallAsync(Ct);
        Assert.NotNull(second);
        Assert.False(second.Updated);

        // 3. Simulated app update: manifest version bumps, popup changes, old chunk removed, new chunk added.
        File.Delete(Path.Combine(source, "chunks", "old-chunk.js"));
        Directory.Delete(Path.Combine(source, "chunks"));
        WriteFile(source, "manifest.json", """{"manifest_version":3,"name":"JMAC","version":"0.2.0"}""");
        WriteFile(source, "popup.html", "<html>v2-longer</html>");
        WriteFile(source, Path.Combine("assets", "new.js"), "console.log('new');");

        var updated = await setup.InstallAsync(Ct);
        Assert.NotNull(updated);
        Assert.True(updated.Updated);
        Assert.Equal("0.2.0", updated.Version);
        Assert.Equal("<html>v2-longer</html>", await File.ReadAllTextAsync(Path.Combine(updated.DirectoryPath, "popup.html"), Ct));
        Assert.True(File.Exists(Path.Combine(updated.DirectoryPath, "assets", "new.js")));
        Assert.False(File.Exists(Path.Combine(updated.DirectoryPath, "chunks", "old-chunk.js")));
        Assert.False(Directory.Exists(Path.Combine(updated.DirectoryPath, "chunks")));
    }

    [Fact]
    public async Task The_manifest_says_the_new_version_only_after_every_other_file_is_there()
    {
        var source = Directory.CreateDirectory(Path.Combine(_root, "app2", "extension")).FullName;
        var data = Directory.CreateDirectory(Path.Combine(_root, "data2")).FullName;
        WriteFile(source, "manifest.json", """{"version":"0.1.0"}""");
        WriteFile(source, Path.Combine("chunks", "page.js"), "old");
        using var setup = new ExtensionSetup(new DesktopOptions { DataDirectory = data, ExtensionDirectory = source });
        var installed = (await setup.InstallAsync(Ct))!.DirectoryPath;

        WriteFile(source, "manifest.json", """{"version":"0.2.0"}""");
        WriteFile(source, Path.Combine("chunks", "page.js"), "new page");

        // A file that cannot be replaced (an antivirus holds it) stops the copy: an open browser must still see the old version.
        var chunk = Path.Combine(installed, "chunks", "page.js");
        await using (new FileStream(chunk, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            await Assert.ThrowsAnyAsync<IOException>(() => setup.InstallAsync(Ct));
        }

        Assert.Contains("0.1.0", await File.ReadAllTextAsync(Path.Combine(installed, "manifest.json"), Ct), StringComparison.Ordinal);

        Assert.Equal("0.2.0", (await setup.InstallAsync(Ct))!.Version);
        Assert.Contains("0.2.0", await File.ReadAllTextAsync(Path.Combine(installed, "manifest.json"), Ct), StringComparison.Ordinal);
        Assert.Equal("new page", await File.ReadAllTextAsync(chunk, Ct));
    }

    [Fact]
    public async Task Returns_null_when_no_bundled_extension_exists()
    {
        var data = Directory.CreateDirectory(Path.Combine(_root, "data-empty")).FullName;
        using var setup = new ExtensionSetup(new DesktopOptions
        {
            DataDirectory = data,
            ExtensionDirectory = Path.Combine(_root, "missing-extension"),
        });

        Assert.Null(await setup.InstallAsync(Ct));
    }

    public void Dispose()
    {
        try
        {
            Directory.Delete(_root, recursive: true);
        }
        catch (IOException)
        {
            // Best-effort cleanup.
        }
    }

    private static void WriteFile(string root, string relativePath, string content)
    {
        var fullPath = Path.Combine(root, relativePath);
        Directory.CreateDirectory(Path.GetDirectoryName(fullPath)!);
        File.WriteAllText(fullPath, content);
    }
}
