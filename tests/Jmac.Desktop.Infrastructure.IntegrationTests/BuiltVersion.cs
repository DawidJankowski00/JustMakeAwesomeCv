using System.Diagnostics;
using System.Text;

namespace Jmac.Desktop.Infrastructure.IntegrationTests;

/// <summary>
/// Copies of a built assembly that say they are another version, so a test has two releases without building twice. Only
/// the version text changes (the same length, so nothing in the file moves); the code still runs.
/// </summary>
internal static class BuiltVersion
{
    /// <summary>Copies <paramref name="source"/> as <paramref name="version"/>; returns the whole version it then reports.</summary>
    public static string Copy(string source, string target, string version, DateTime written)
    {
        var built = FileVersionInfo.GetVersionInfo(source).ProductVersion;
        Assert.False(string.IsNullOrEmpty(built), $"{source} has no version.");
        var number = built.Split('+')[0];
        Assert.True(number.Length == version.Length, $"{version} must be as long as {number}, the version {source} was built with.");
        var changed = version + built[number.Length..];

        var bytes = File.ReadAllBytes(source);
        // The assembly's attribute (its length, then UTF-8) and the Windows file properties (UTF-16).
        Assert.True(Replace(bytes, Attribute(built), Attribute(changed)), $"{source} does not carry {built} as its version attribute.");
        Assert.True(Replace(bytes, Encoding.Unicode.GetBytes(built), Encoding.Unicode.GetBytes(changed)), $"{source} has no file properties.");

        Directory.CreateDirectory(Path.GetDirectoryName(target)!);
        File.WriteAllBytes(target, bytes);
        File.SetLastWriteTimeUtc(target, written);
        return changed;
    }

    private static byte[] Attribute(string text)
    {
        Assert.InRange(text.Length, 1, 127);
        return [(byte)text.Length, .. Encoding.UTF8.GetBytes(text)];
    }

    private static bool Replace(byte[] bytes, byte[] from, byte[] to)
    {
        var found = false;
        var position = 0;
        while (bytes.AsSpan(position).IndexOf(from) is var index and >= 0)
        {
            to.CopyTo(bytes, position + index);
            position += index + to.Length;
            found = true;
        }

        return found;
    }
}
