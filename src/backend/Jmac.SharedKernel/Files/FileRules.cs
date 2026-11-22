using System.Buffers;

namespace Jmac.SharedKernel.Files;

/// <summary>
/// Allowed offer file types, the size limit, file and folder names and content signature checks: the API's rules,
/// also used by the desktop app to decide which files of the working folder can be uploaded.
/// </summary>
public static class FileRules
{
    public const long MaxSizeBytes = 25 * 1024 * 1024;
    public const int HeaderLength = 512;

    /// <summary>Characters a file or folder name cannot contain (they are not allowed in Windows names).</summary>
    public static readonly SearchValues<char> InvalidNameCharacters = SearchValues.Create("<>:\"/\\|?*");

    public const int MaxFileNameLength = 255;

    public const int MaxFolderNameLength = 120;

    private static ReadOnlySpan<byte> PngSignature => [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];

    private static ReadOnlySpan<byte> JpegSignature => [0xFF, 0xD8, 0xFF];

    private static readonly Dictionary<string, (string ContentType, FileKind Kind)> Extensions = new(StringComparer.OrdinalIgnoreCase)
    {
        [".pdf"] = ("application/pdf", FileKind.Pdf),
        [".docx"] = ("application/vnd.openxmlformats-officedocument.wordprocessingml.document", FileKind.Zip),
        [".zip"] = ("application/zip", FileKind.Zip),
        [".png"] = ("image/png", FileKind.Png),
        [".jpg"] = ("image/jpeg", FileKind.Jpeg),
        [".jpeg"] = ("image/jpeg", FileKind.Jpeg),
        [".txt"] = ("text/plain", FileKind.Text),
        [".md"] = ("text/markdown", FileKind.Text),
        [".eml"] = ("message/rfc822", FileKind.Text),
    };

    private enum FileKind
    {
        Pdf,
        Zip,
        Png,
        Jpeg,
        Text,
    }

    /// <summary>Content type for an allowed file name, or null when the extension is not allowed.</summary>
    public static string? ContentTypeFor(string fileName) =>
        Extensions.TryGetValue(Path.GetExtension(fileName), out var entry) ? entry.ContentType : null;

    /// <summary>A file name the API accepts: an allowed type, no reserved or control characters, not only dots, not ending with a dot or space.</summary>
    public static bool IsAllowedFileName(string? name) =>
        !string.IsNullOrEmpty(name)
        && name.Length <= MaxFileNameLength
        && HasValidCharacters(name)
        && name.Trim().Trim('.').Length > 0
        && !name.EndsWith(' ')
        && !name.EndsWith('.')
        && ContentTypeFor(name) is not null;

    /// <summary>A folder name the API accepts.</summary>
    public static bool IsAllowedFolderName(string? name) =>
        !string.IsNullOrWhiteSpace(name)
        && name.Length <= MaxFolderNameLength
        && HasValidCharacters(name)
        && name.Trim() is not ("." or "..");

    /// <summary>No reserved or control characters.</summary>
    public static bool HasValidCharacters(string name) =>
        name.AsSpan().IndexOfAny(InvalidNameCharacters) < 0 && !name.Any(char.IsControl);

    /// <summary>Checks the first bytes of the uploaded content against the declared type.</summary>
    public static bool MatchesSignature(string fileName, ReadOnlySpan<byte> header)
    {
        if (!Extensions.TryGetValue(Path.GetExtension(fileName), out var entry))
        {
            return false;
        }

        return entry.Kind switch
        {
            FileKind.Pdf => header.StartsWith("%PDF-"u8),
            FileKind.Zip => header.StartsWith("PK\u0003\u0004"u8),
            FileKind.Png => header.StartsWith(PngSignature),
            FileKind.Jpeg => header.StartsWith(JpegSignature),
            FileKind.Text => header.IndexOf((byte)0) < 0,
            _ => false,
        };
    }
}
