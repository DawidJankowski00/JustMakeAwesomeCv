using System.Diagnostics;
using Jmac.Desktop.Infrastructure.Data;
using Jmac.Desktop.Infrastructure.Mcp;
using Jmac.SharedKernel.Local;
using Microsoft.Data.Sqlite;

namespace Jmac.Desktop.Infrastructure.IntegrationTests;

/// <summary>The one-time move of the user's data out of the earlier folder, on real files and SQLite databases.</summary>
public sealed class DataFolderTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("jmac-data-folder-").FullName;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private string Current => Path.Combine(_root, "JustMakeAwsomeCv");

    private string Legacy => Path.Combine(_root, "old", "Data");

    private string Backup => Legacy + DataFolder.BackupSuffix;

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        Directory.Delete(_root, recursive: true);
    }

    [Fact]
    public void Without_earlier_data_the_folder_is_the_current_one_and_nothing_is_made()
    {
        var result = Folder().Prepare();

        Assert.Equal(new DataFolderResult(Current, DataFolderState.Current), result);
        Assert.Equal(Current, Folder().Resolve());
        Assert.Empty(Directory.EnumerateFileSystemEntries(_root));
    }

    [Fact]
    public async Task Moves_the_databases_files_and_keys_once_and_keeps_the_earlier_folder_as_a_backup()
    {
        await MakeLegacyAsync();
        Assert.Equal(Legacy, Folder().Resolve());

        var result = Folder().Prepare();

        Assert.Equal(new DataFolderResult(Current, DataFolderState.Moved), result);
        Assert.Equal(Current, Folder().Resolve());
        Assert.Equal(["desktop", "still in the log"], Rows(Path.Combine(Current, "jmac.db")));
        Assert.Equal(["server"], Rows(Path.Combine(Current, "server", "jmac.db")));
        Assert.Equal("a stored file", await File.ReadAllTextAsync(Path.Combine(Current, "server", "files", "users", "u1", "cv.pdf"), Ct));
        Assert.Equal("backup", await File.ReadAllTextAsync(Path.Combine(Current, "server", "backups", "jmac-20261125-1200.db"), Ct));
        Assert.Equal(Secret, LocalClientSecret.TryReadBase64(LocalDataPaths.ClientKeyPath(Current)));

        // Not copied: what the app installs again, and locks.
        Assert.False(Directory.Exists(Path.Combine(Current, "mcp")));
        Assert.False(Directory.Exists(Path.Combine(Current, "extension")));
        Assert.Empty(Directory.EnumerateFiles(Current, "*.lock", SearchOption.AllDirectories));

        // The earlier folder is out of the way, whole.
        Assert.False(Directory.Exists(Legacy));
        Assert.True(File.Exists(Path.Combine(Backup, "mcp", McpServerSetup.ExecutableName)));
        Assert.Equal(["server"], Rows(Path.Combine(Backup, "server", "jmac.db")));

        // The next start moves nothing.
        Assert.Equal(new DataFolderResult(Current, DataFolderState.Current), Folder().Prepare());
    }

    [Theory]
    [InlineData("jmac.db")]
    [InlineData("server/jmac.db")]
    [InlineData("server/files/users/u1/cv.pdf")]
    public async Task An_interrupted_move_leaves_the_earlier_folder_in_use_and_the_next_start_moves_it(string at)
    {
        await MakeLegacyAsync();
        var interrupted = new DataFolder(Current, Legacy)
        {
            Copying = file =>
            {
                if (file.Replace('\\', '/') == at)
                {
                    throw new IOException("The disk is full.");
                }
            },
        };

        var result = interrupted.Prepare();

        Assert.Equal((Legacy, DataFolderState.Waiting), (result.Directory, result.State));
        Assert.Contains("The disk is full.", result.Problem, StringComparison.Ordinal);
        Assert.False(Directory.Exists(Current));
        Assert.Equal(["server"], Rows(Path.Combine(Legacy, "server", "jmac.db")));

        Assert.Equal(DataFolderState.Moved, Folder().Prepare().State);
        Assert.Equal(["desktop", "still in the log"], Rows(Path.Combine(Current, "jmac.db")));
    }

    [Fact]
    public async Task Leftovers_of_a_move_that_was_killed_are_not_used()
    {
        await MakeLegacyAsync();
        Directory.CreateDirectory(Current + ".moving");
        await File.WriteAllTextAsync(Path.Combine(Current + ".moving", "jmac.db"), "half a database", Ct);

        Assert.Equal(Legacy, Folder().Resolve());
        Assert.Equal(DataFolderState.Moved, Folder().Prepare().State);

        Assert.Equal(["desktop", "still in the log"], Rows(Path.Combine(Current, "jmac.db")));
        Assert.False(Directory.Exists(Current + ".moving"));
    }

    [Fact]
    public async Task A_move_killed_before_the_earlier_folder_was_set_aside_is_finished_without_copying_again()
    {
        await MakeLegacyAsync();
        Folder().Prepare();
        Directory.Move(Backup, Legacy);
        Insert(Path.Combine(Current, "jmac.db"), "new since the move");

        Assert.Equal(Current, Folder().Resolve());
        Assert.Equal(new DataFolderResult(Current, DataFolderState.Current), Folder().Prepare());

        Assert.Contains("new since the move", Rows(Path.Combine(Current, "jmac.db")));
        Assert.False(Directory.Exists(Legacy));
        Assert.True(Directory.Exists(Backup));
    }

    [Fact]
    public async Task Data_in_use_is_not_moved_until_the_program_ends()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Only Windows tells that another program has the file open.");
        await MakeLegacyAsync();
        using (var running = Open(Path.Combine(Legacy, "server", "jmac.db")))
        {
            var result = Folder().Prepare();

            Assert.Equal((Legacy, DataFolderState.Waiting), (result.Directory, result.State));
            Assert.False(Directory.Exists(Current));
        }

        Assert.Equal(DataFolderState.Moved, Folder().Prepare().State);
    }

    [Fact]
    public async Task A_damaged_database_is_not_moved()
    {
        await MakeLegacyAsync();
        await File.WriteAllTextAsync(Path.Combine(Legacy, "server", "jmac.db"), "this is not a database", Ct);

        var result = Folder().Prepare();

        Assert.Equal((Legacy, DataFolderState.Waiting), (result.Directory, result.State));
        Assert.False(Directory.Exists(Current));
    }

    [Fact]
    public async Task A_folder_with_something_else_is_never_mixed_with_the_data()
    {
        await MakeLegacyAsync();
        Directory.CreateDirectory(Current);
        await File.WriteAllTextAsync(Path.Combine(Current, "notes.txt"), "mine", Ct);

        Assert.Equal((Legacy, DataFolderState.Waiting), (Folder().Prepare().Directory, Folder().Prepare().State));

        Assert.Equal(["notes.txt"], Directory.EnumerateFileSystemEntries(Current).Select(Path.GetFileName));
        Assert.True(Directory.Exists(Legacy));
    }

    [Fact]
    public async Task Data_in_both_folders_without_a_move_keeps_the_earlier_one()
    {
        // For example an API started by hand made a database in the current folder before the app moved the data.
        await MakeLegacyAsync();
        Directory.CreateDirectory(Path.Combine(Current, "server"));
        Insert(Path.Combine(Current, "server", "jmac.db"), "a stray one");

        Assert.Equal(Legacy, Folder().Resolve());
        Assert.Equal(DataFolderState.Waiting, Folder().Prepare().State);

        Assert.Equal(["server"], Rows(Path.Combine(Legacy, "server", "jmac.db")));
        Assert.Equal(["a stray one"], Rows(Path.Combine(Current, "server", "jmac.db")));
    }

    [Fact]
    public async Task A_private_copy_of_the_earlier_folder_is_never_moved()
    {
        await MakeLegacyAsync();
        var redirected = new DataFolder(Current, Legacy) { IsRedirected = _ => true };

        Assert.Equal((Legacy, DataFolderState.Waiting), (redirected.Prepare().Directory, redirected.Prepare().State));
        Assert.False(Directory.Exists(Current));

        // Once the data is in the current folder, the private copy is ignored and left alone.
        Directory.CreateDirectory(Current);
        Insert(Path.Combine(Current, "jmac.db"), "the data");
        Assert.Equal(Current, redirected.Resolve());
        Assert.Equal(new DataFolderResult(Current, DataFolderState.Current), redirected.Prepare());
        Assert.True(Directory.Exists(Legacy));
    }

    [Fact]
    public async Task When_the_earlier_folder_cannot_be_set_aside_its_mcp_server_is()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Only Windows keeps a folder with an open file from being renamed.");
        await MakeLegacyAsync();
        var server = Path.Combine(Legacy, "mcp", McpServerSetup.ExecutableName);
        Directory.CreateDirectory(Path.Combine(Legacy, "logs"));
        await using (var log = new FileStream(Path.Combine(Legacy, "logs", "mcp.log"), FileMode.Create, FileAccess.Write, FileShare.ReadWrite))
        {
            Assert.Equal(DataFolderState.Moved, Folder().Prepare().State);

            Assert.True(Directory.Exists(Legacy));
            Assert.False(File.Exists(server));
            Assert.Equal(Current, Folder().Resolve());
        }

        // Set aside at the next start.
        Assert.Equal(new DataFolderResult(Current, DataFolderState.Current), Folder().Prepare());
        Assert.False(Directory.Exists(Legacy));
    }

    [Fact]
    public async Task Two_starts_at_once_move_the_data_once()
    {
        await MakeLegacyAsync();

        var results = await Task.WhenAll(Enumerable.Range(0, 4).Select(_ => Task.Run(() => Folder().Prepare(), Ct)));

        Assert.All(results, result => Assert.Equal(Current, result.Directory));
        Assert.Single(results, result => result.State == DataFolderState.Moved);
        Assert.Equal(["desktop", "still in the log"], Rows(Path.Combine(Current, "jmac.db")));
    }

    [Fact]
    public void The_default_folder_is_outside_app_data_on_windows_and_the_api_shares_it()
    {
        Assert.Equal(LocalDataPaths.DefaultDataDirectory(), DesktopPaths.DefaultDataDirectory());
        if (!OperatingSystem.IsWindows())
        {
            Assert.Null(LocalDataPaths.LegacyDataDirectory());
            return;
        }

        var appData = Path.GetDirectoryName(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData))! + Path.DirectorySeparatorChar;
        Assert.False(LocalDataPaths.DefaultDataDirectory().StartsWith(appData, StringComparison.OrdinalIgnoreCase));
        Assert.StartsWith(appData, LocalDataPaths.LegacyDataDirectory(), StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void A_folder_whose_files_are_really_in_a_packages_private_folder_is_redirected()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Packaged apps exist on Windows only.");
        var real = Directory.CreateDirectory(Path.Combine(_root, "Packages", "Some.App_abc", "LocalCache", "Local", "Data")).FullName;
        var seen = Path.Combine(_root, "Data");
        Junction(seen, real);
        var plain = Directory.CreateDirectory(Path.Combine(_root, "plain")).FullName;

        Assert.True(RedirectedFiles.IsRedirected(seen));
        // Opened by its own name, it is what was asked for.
        Assert.False(RedirectedFiles.IsRedirected(real));
        Assert.False(RedirectedFiles.IsRedirected(plain));
        Assert.False(RedirectedFiles.IsRedirected(Path.Combine(_root, "missing")));
        Assert.Empty(Directory.EnumerateFileSystemEntries(real));
        Directory.Delete(seen); // The link only.
    }

    private static string Secret { get; } = Convert.ToBase64String(Enumerable.Range(1, LocalClientSecret.ByteLength).Select(i => (byte)i).ToArray());

    private DataFolder Folder() => new(Current, Legacy);

    /// <summary>The data as an earlier version left it: a row still only in the write-ahead log, protected keys, files and programs.</summary>
    private async Task MakeLegacyAsync()
    {
        Directory.CreateDirectory(Path.Combine(Legacy, "server", "backups"));
        Directory.CreateDirectory(Path.Combine(Legacy, "server", "files", "users", "u1"));
        Directory.CreateDirectory(Path.Combine(Legacy, "mcp"));
        Directory.CreateDirectory(Path.Combine(Legacy, "extension"));
        Insert(Path.Combine(Legacy, "server", "jmac.db"), "server");
        await MakeDatabaseWithOpenLogAsync(Path.Combine(Legacy, "jmac.db"));
        await File.WriteAllTextAsync(Path.Combine(Legacy, "server", "files", "users", "u1", "cv.pdf"), "a stored file", Ct);
        await File.WriteAllTextAsync(Path.Combine(Legacy, "server", "backups", "jmac-20261125-1200.db"), "backup", Ct);
        await File.WriteAllBytesAsync(LocalDataPaths.ClientKeyPath(Legacy), LocalClientSecret.Protect(Convert.FromBase64String(Secret)), Ct);
        await File.WriteAllTextAsync(Path.Combine(Legacy, "mcp", McpServerSetup.ExecutableName), "the server", Ct);
        await File.WriteAllTextAsync(Path.Combine(Legacy, "extension", "manifest.json"), "{}", Ct);
        foreach (var held in new[] { "write.lock", "sync.lock", Path.Combine("server", "keys.lock") })
        {
            await File.WriteAllTextAsync(Path.Combine(Legacy, held), string.Empty, Ct);
        }
    }

    /// <summary>A copy taken while a connection is open: its last row is only in the <c>-wal</c> file, as after a crash.</summary>
    private async Task MakeDatabaseWithOpenLogAsync(string path)
    {
        var live = Path.Combine(_root, "live.db");
        Insert(live, "desktop");
        using (var connection = Open(live))
        {
            Execute(connection, "PRAGMA wal_autocheckpoint = 0;");
            Execute(connection, "INSERT INTO Rows (Text) VALUES ('still in the log');");
            foreach (var part in new[] { string.Empty, "-wal" })
            {
                await using var source = new FileStream(live + part, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                await using var target = File.Create(path + part);
                await source.CopyToAsync(target, Ct);
            }
        }

        foreach (var part in new[] { string.Empty, "-wal", "-shm" })
        {
            File.Delete(live + part);
        }
    }

    private static void Insert(string database, string text)
    {
        using var connection = Open(database);
        Execute(connection, "PRAGMA journal_mode = WAL;");
        Execute(connection, "CREATE TABLE IF NOT EXISTS Rows (Text TEXT NOT NULL);");
        using var insert = connection.CreateCommand();
        insert.CommandText = "INSERT INTO Rows (Text) VALUES (@text);";
        insert.Parameters.AddWithValue("@text", text);
        insert.ExecuteNonQuery();
    }

    private static List<string> Rows(string database)
    {
        using var connection = Open(database);
        using var select = connection.CreateCommand();
        select.CommandText = "SELECT Text FROM Rows ORDER BY rowid;";
        using var reader = select.ExecuteReader();
        var rows = new List<string>();
        while (reader.Read())
        {
            rows.Add(reader.GetString(0));
        }

        return rows;
    }

    private static SqliteConnection Open(string database)
    {
        var connection = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = database, Pooling = false }.ToString());
        connection.Open();
        return connection;
    }

    private static void Execute(SqliteConnection connection, string statement)
    {
        using var command = connection.CreateCommand();
#pragma warning disable CA2100 // Test-only constant statements.
        command.CommandText = statement;
#pragma warning restore CA2100
        command.ExecuteNonQuery();
    }

    private static void Junction(string link, string target)
    {
        using var mklink = Process.Start(new ProcessStartInfo("cmd.exe") { ArgumentList = { "/c", "mklink", "/J", link, target }, UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true })!;
        mklink.WaitForExit();
        Assert.Equal(0, mklink.ExitCode);
    }
}
