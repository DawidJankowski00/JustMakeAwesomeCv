using System.ComponentModel.DataAnnotations;
using System.Net;
using System.Text;
using Jmac.SharedKernel.Results;
using Microsoft.Extensions.Logging;

namespace Jmac.Modules.Cv.Features;

/// <summary>Settings of the PDF renderer service (section <c>PdfRenderer</c>).</summary>
public sealed class PdfRendererOptions
{
    public const string SectionName = "PdfRenderer";

    /// <summary>
    /// The renderer's address: the Aspire service name locally (<c>https+http://pdf-renderer</c>), its
    /// internal Container Apps address in Azure.
    /// </summary>
    [Required]
    public string BaseUrl { get; set; } = "https+http://pdf-renderer";

    /// <summary>The renderer scales to zero: the first request may wait for it to start.</summary>
    [Range(10, 300)]
    public int TimeoutSeconds { get; set; } = 90;
}

/// <summary>Prints CV content (CVMaker JSON) to PDF.</summary>
public interface IPdfRenderer
{
    Task<Result<byte[]>> RenderAsync(string content, CancellationToken cancellationToken);
}

/// <summary>The PDF renderer service (Jmac.PdfRenderer: headless Chromium with the same templates as the web preview).</summary>
internal sealed partial class HttpPdfRenderer(HttpClient http, ILogger<HttpPdfRenderer> logger) : IPdfRenderer
{
    private static readonly Uri Render = new("render", UriKind.Relative);

    public async Task<Result<byte[]>> RenderAsync(string content, CancellationToken cancellationToken)
    {
        try
        {
            using var request = new StringContent(content, Encoding.UTF8, "application/json");
            using var response = await http.PostAsync(Render, request, cancellationToken);
            if (response.StatusCode == HttpStatusCode.UnprocessableEntity)
            {
                return Error.Unprocessable("cv_content_unprintable", "The CV content cannot be printed. Open it in the editor and save it again.");
            }

            if (!response.IsSuccessStatusCode)
            {
                LogFailed(logger, (int)response.StatusCode);
                return Unavailable();
            }

            return await response.Content.ReadAsByteArrayAsync(cancellationToken);
        }
        catch (Exception exception) when (exception is HttpRequestException or TaskCanceledException or TimeoutException
            && !cancellationToken.IsCancellationRequested)
        {
            LogUnreachable(logger, exception);
            return Unavailable();
        }
    }

    private static Error Unavailable() =>
        Error.Unavailable("pdf_unavailable", "The PDF could not be made right now. Try again in a minute.", TimeSpan.FromSeconds(30));

    [LoggerMessage(Level = LogLevel.Warning, Message = "The PDF renderer answered {Status}.")]
    private static partial void LogFailed(ILogger logger, int status);

    [LoggerMessage(Level = LogLevel.Warning, Message = "The PDF renderer could not be reached.")]
    private static partial void LogUnreachable(ILogger logger, Exception exception);
}
