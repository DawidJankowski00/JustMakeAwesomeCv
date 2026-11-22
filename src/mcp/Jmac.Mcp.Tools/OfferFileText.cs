using System.Security.Cryptography;
using System.Text;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Wordprocessing;
using Jmac.Desktop.Core.Files;
using ModelContextProtocol;
using UglyToad.PdfPig;
using UglyToad.PdfPig.DocumentLayoutAnalysis.TextExtractor;

namespace Jmac.Mcp.Tools;

/// <summary>
/// The ids of an offer's files: the model never gives a path, only an id from <c>list_offer_files</c>, which is looked up in
/// the offer's folder again. The id is the folder's id and the file's name hashed, so it stays the same while the file does.
/// </summary>
internal static class OfferFileIds
{
    public static string For(FolderEntry folder, FileEntry file) =>
        Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes($"{folder.Id:N}/{file.Name}")))[..32];
}

/// <summary>The text of an offer's file: PDF, DOCX and plain text files.</summary>
internal static class TextExtractor
{
    /// <summary>The largest file read (the same as the server's upload limit).</summary>
    public const long MaxFileBytes = 25 * 1024 * 1024;

    private static readonly HashSet<string> TextExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".txt", ".md", ".markdown", ".eml", ".csv", ".json", ".xml", ".yaml", ".yml", ".html", ".htm", ".log",
        ".cs", ".py", ".js", ".ts", ".tsx", ".jsx", ".java", ".kt", ".go", ".rb", ".php", ".sql", ".sh", ".ps1", ".css",
    };

    public static bool CanRead(string fileName)
    {
        var extension = Path.GetExtension(fileName);
        return extension.Equals(".pdf", StringComparison.OrdinalIgnoreCase)
            || extension.Equals(".docx", StringComparison.OrdinalIgnoreCase)
            || TextExtensions.Contains(extension);
    }

    /// <exception cref="McpException">Not a type with text, too large, or not readable.</exception>
    public static string Read(string path)
    {
        if (!CanRead(path))
        {
            throw new McpException("This file has no text to read: PDF, DOCX and text files can be read.");
        }

        if (new FileInfo(path).Length > MaxFileBytes)
        {
            throw new McpException("This file is larger than 25 MB.");
        }

        try
        {
            return Path.GetExtension(path).ToUpperInvariant() switch
            {
                ".PDF" => Pdf(path),
                ".DOCX" => Docx(path),
                _ => File.ReadAllText(path),
            };
        }
        catch (Exception exception) when (exception is not McpException and not OperationCanceledException)
        {
            // A damaged or protected document, or a file another app keeps open.
            throw new McpException("The file could not be read (it may be damaged, protected or open in another app).", exception);
        }
    }

    private static string Pdf(string path)
    {
        using var document = PdfDocument.Open(path);
        var text = new StringBuilder();
        foreach (var page in document.GetPages())
        {
            if (text.Length > 0)
            {
                text.Append("\n\n");
            }

            text.Append(ContentOrderTextExtractor.GetText(page));
        }

        return text.ToString();
    }

    private static string Docx(string path)
    {
        using var document = WordprocessingDocument.Open(path, isEditable: false);
        var body = document.MainDocumentPart?.Document?.Body;
        return body is null ? string.Empty : string.Join('\n', body.Descendants<Paragraph>().Select(p => p.InnerText));
    }
}
