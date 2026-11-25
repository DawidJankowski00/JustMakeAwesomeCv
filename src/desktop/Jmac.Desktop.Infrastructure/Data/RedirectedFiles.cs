using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Text.RegularExpressions;
using Microsoft.Win32.SafeHandles;

namespace Jmac.Desktop.Infrastructure.Data;

/// <summary>
/// Windows gives the processes a packaged (MSIX) app starts a private copy of what they write under <c>AppData</c>, and
/// that copy then hides the real file from them. They carry no package identity, so only the files' real paths tell.
/// </summary>
public static partial class RedirectedFiles
{
    /// <summary>Whether this process writes into a package's private copy instead of <paramref name="directory"/>.</summary>
    public static bool IsRedirected(string directory)
    {
        ArgumentNullException.ThrowIfNull(directory);
        if (!OperatingSystem.IsWindows() || !Directory.Exists(directory))
        {
            return false;
        }

        try
        {
            using var probe = new FileStream(
                Path.Combine(directory, $".{Guid.NewGuid():N}.probe"), FileMode.CreateNew, FileAccess.Write, FileShare.None, bufferSize: 1, FileOptions.DeleteOnClose);
            return IsPackagePrivate(FinalPath(probe.SafeFileHandle)) && !IsPackagePrivate(Path.GetFullPath(directory));
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // A folder this process cannot write to has no private copies.
            return false;
        }
    }

    internal static bool IsPackagePrivate(string path) => PackagePrivateFolder().IsMatch(path);

    [SupportedOSPlatform("windows")]
    private static string FinalPath(SafeFileHandle handle)
    {
        var buffer = new char[1024];
        var length = GetFinalPathNameByHandle(handle, buffer, (uint)buffer.Length, 0);
        if (length > buffer.Length)
        {
            buffer = new char[length];
            length = GetFinalPathNameByHandle(handle, buffer, (uint)buffer.Length, 0);
        }

        return length > 0 && length <= buffer.Length ? new string(buffer, 0, (int)length) : string.Empty;
    }

    [GeneratedRegex(@"\\Packages\\[^\\]+\\LocalCache\\(Local|Roaming)(\\|$)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex PackagePrivateFolder();

    [LibraryImport("kernel32.dll", EntryPoint = "GetFinalPathNameByHandleW", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    private static partial uint GetFinalPathNameByHandle(SafeFileHandle file, [Out] char[] path, uint length, uint flags);
}
