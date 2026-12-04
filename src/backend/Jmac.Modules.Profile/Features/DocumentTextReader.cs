using System.Text;
using Jmac.SharedKernel.Contracts;
using Jmac.SharedKernel.Results;
using UglyToad.PdfPig;
using UglyToad.PdfPig.Core;
using UglyToad.PdfPig.DocumentLayoutAnalysis.TextExtractor;

namespace Jmac.Modules.Profile.Features;

/// <summary>
/// The text layer of a PDF the user gave (their CV or LinkedIn's "Save to PDF"), read on this computer. There is no
/// OCR: a scanned PDF (pages without text) is refused with its own code. Nothing is stored.
/// </summary>
internal static class DocumentTextReader
{
    public static Error TooLarge => Error.Validation("document_too_large", $"The PDF is larger than {DocumentLimits.MaxFileBytes / 1024 / 1024} MB.");

    public static Result<DocumentTextResponse> Read(byte[] pdf)
    {
        ArgumentNullException.ThrowIfNull(pdf);
        if (pdf.Length > DocumentLimits.MaxFileBytes)
        {
            return TooLarge;
        }

        if (pdf.Length < 5 || !pdf.AsSpan(0, 5).SequenceEqual("%PDF-"u8))
        {
            return Error.Validation("document_not_pdf", "The file is not a PDF.");
        }

        try
        {
            using var document = PdfDocument.Open(pdf);
            if (document.NumberOfPages > DocumentLimits.MaxPages)
            {
                return Error.Validation("document_too_many_pages", $"The PDF has more than {DocumentLimits.MaxPages} pages.");
            }

            var text = new StringBuilder();
            foreach (var page in document.GetPages())
            {
                if (text.Length > 0)
                {
                    text.Append("\n\n");
                }

                text.Append(ContentOrderTextExtractor.GetText(page));
                if (text.Length > IProfileDocumentReader.MaxTextLength)
                {
                    return Error.Validation("document_too_long", $"The PDF has more than {IProfileDocumentReader.MaxTextLength} characters of text.");
                }
            }

            var result = text.ToString().Trim();
            return result.Count(char.IsLetter) < DocumentLimits.MinLetters
                ? Error.Validation("document_no_text", "The PDF has no text to read (a scanned page?). Save the CV as a PDF with text, e.g. from Word or LinkedIn's \"Save to PDF\".")
                : new DocumentTextResponse(result, document.NumberOfPages);
        }
        catch (PdfDocumentFormatException)
        {
            return Error.Validation("document_unreadable", "The PDF could not be read.");
        }
        catch (InvalidOperationException)
        {
            return Error.Validation("document_unreadable", "The PDF could not be read.");
        }
    }
}
