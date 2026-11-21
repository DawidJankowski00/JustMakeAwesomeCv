using System.Text;
using System.Text.Json;
using Jmac.PdfRenderer;
using Jmac.ServiceDefaults;
using Microsoft.Extensions.Options;

// `--install-browser` downloads the headless Chromium this Playwright version needs (with its system
// libraries) and exits: the container image runs it once while it is built.
if (args.Contains("--install-browser", StringComparer.Ordinal))
{
    return Microsoft.Playwright.Program.Main(["install", "--with-deps", "--only-shell", "chromium"]);
}

var builder = WebApplication.CreateBuilder(args);

builder.AddServiceDefaults();

builder.Services.AddOptions<RendererOptions>()
    .Bind(builder.Configuration.GetSection(RendererOptions.SectionName))
    .PostConfigure(options =>
    {
        // A relative path is relative to the app (the container image keeps the pages next to it).
        if (!string.IsNullOrWhiteSpace(options.PagesPath))
        {
            options.PagesPath = Path.GetFullPath(options.PagesPath, builder.Environment.ContentRootPath);
        }
    })
    .ValidateDataAnnotations()
    .ValidateOnStart();
builder.Services.AddSingleton<PdfBrowser>();
builder.Services.AddProblemDetails();
builder.Services.AddHealthChecks()
    .AddCheck<RenderPageCheck>("render-page");

var app = builder.Build();

app.UseExceptionHandler();
app.MapDefaultEndpoints();

// Internal only (no public ingress): the API sends the CV document of a version and stores the PDF.
app.MapPost("/render", async (HttpRequest request, PdfBrowser browser, IOptions<RendererOptions> options, ILogger<PdfBrowser> logger, CancellationToken cancellationToken) =>
{
    var settings = options.Value;
    if (request.ContentLength > settings.MaxDocumentBytes)
    {
        return Results.Problem(statusCode: StatusCodes.Status413PayloadTooLarge, title: "The CV document is too large.");
    }

    // Without a Content-Length (chunked), stop reading at the limit instead of buffering everything first.
    var document = await RequestDocument.ReadAsync(request.Body, settings.MaxDocumentBytes, cancellationToken);
    if (document is null)
    {
        return Results.Problem(statusCode: StatusCodes.Status413PayloadTooLarge, title: "The CV document is too large.");
    }

    try
    {
        using var parsed = JsonDocument.Parse(document);
        if (parsed.RootElement.ValueKind != JsonValueKind.Object)
        {
            return Results.Problem(statusCode: StatusCodes.Status422UnprocessableEntity, title: "The CV document must be a JSON object.");
        }
    }
    catch (JsonException)
    {
        return Results.Problem(statusCode: StatusCodes.Status422UnprocessableEntity, title: "The CV document is not valid JSON.");
    }

    using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
    timeout.CancelAfter(TimeSpan.FromSeconds(settings.TimeoutSeconds));
    try
    {
        var (pdf, pages) = await browser.RenderAsync(document, timeout.Token);
        request.HttpContext.Response.Headers["X-Page-Count"] = pages.ToString(System.Globalization.CultureInfo.InvariantCulture);
        return Results.File(pdf, "application/pdf");
    }
    catch (InvalidCvDocumentException invalid)
    {
        return Results.Problem(statusCode: StatusCodes.Status422UnprocessableEntity, title: "The CV document is not valid.", detail: invalid.Reason);
    }
    catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
    {
        RendererLog.TimedOut(logger, settings.TimeoutSeconds);
        return Results.Problem(statusCode: StatusCodes.Status503ServiceUnavailable, title: "Rendering took too long.");
    }
});

await app.RunAsync();
return 0;
