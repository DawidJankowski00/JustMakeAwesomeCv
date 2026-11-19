namespace Jmac.Modules.Offers.Domain;

/// <summary>Allowed offer file types, the size limit and content signature checks.</summary>
public static class FileRules
{
    public const long MaxSizeBytes = 25 * 1024 * 1024;
    public const int HeaderLength = 512;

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
