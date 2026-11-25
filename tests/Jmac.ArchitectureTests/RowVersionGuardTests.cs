using System.Text.RegularExpressions;

namespace Jmac.ArchitectureTests;

/// <summary>
/// Bulk updates bypass the interceptor that stamps row versions: a row changed by a bare <c>ExecuteUpdate</c> keeps
/// its old ETag and version. Every bulk update goes through <c>RowVersions.ExecuteUpdateWithNewVersionAsync</c>.
/// </summary>
public sealed partial class RowVersionGuardTests
{
    private const string HelperFile = "src/backend/Jmac.Infrastructure/Persistence/RowVersions.cs";

    [Fact]
    public void ExecuteUpdate_is_called_only_by_the_row_version_helper()
    {
        var root = FindRepositoryRoot();
        var offenders = Directory.EnumerateFiles(Path.Combine(root, "src"), "*.cs", SearchOption.AllDirectories)
            .Select(file => Path.GetRelativePath(root, file).Replace('\\', '/'))
            .Where(file => !file.Contains("/bin/", StringComparison.Ordinal) && !file.Contains("/obj/", StringComparison.Ordinal))
            .Where(file => file != HelperFile && BareExecuteUpdate().IsMatch(File.ReadAllText(Path.Combine(root, file))))
            .Order(StringComparer.Ordinal)
            .ToList();

        Assert.True(File.Exists(Path.Combine(root, HelperFile)), $"The helper '{HelperFile}' moved; update this test.");
        Assert.True(offenders.Count == 0, "Use ExecuteUpdateWithNewVersionAsync (or load and save) instead of ExecuteUpdate in: " + string.Join(", ", offenders));
    }

    private static string FindRepositoryRoot()
    {
        var current = new DirectoryInfo(AppContext.BaseDirectory);
        while (current is not null && !File.Exists(Path.Combine(current.FullName, "JustMakeAwsomeCv.slnx")))
        {
            current = current.Parent;
        }

        return current?.FullName ?? throw new InvalidOperationException("Repository root not found.");
    }

    [GeneratedRegex(@"\bExecuteUpdate(Async)?\s*\(", RegexOptions.CultureInvariant)]
    private static partial Regex BareExecuteUpdate();
}
