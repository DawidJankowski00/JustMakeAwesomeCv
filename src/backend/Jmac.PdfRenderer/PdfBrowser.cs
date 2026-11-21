using Microsoft.Extensions.Options;
using Microsoft.Playwright;

namespace Jmac.PdfRenderer;

/// <summary>The CV document could not be read (not the CVMaker schema).</summary>
public sealed class InvalidCvDocumentException(string reason) : Exception($"The CV document is not valid: {reason}.")
{
    public string Reason { get; } = reason;
}

/// <summary>
/// Prints CV documents to PDF with headless Chromium. Each document gets a fresh browser context that sees
/// only the built render page: its files are served from <see cref="RendererOptions.PagesPath"/> through
/// request interception and every other request is blocked, so a document cannot make the renderer fetch
/// anything. The browser starts with the first document and is started again if it goes away.
/// </summary>
public sealed partial class PdfBrowser(IOptions<RendererOptions> options, ILogger<PdfBrowser> logger) : IAsyncDisposable
{
    /// <summary>The made-up origin of the render page inside the browser; it never reaches the network.</summary>
    private const string PageOrigin = "https://render.invalid";

    private readonly RendererOptions _options = options.Value;
    private readonly SemaphoreSlim _slots = new(options.Value.MaxConcurrency);
    private readonly SemaphoreSlim _start = new(1);
    private IPlaywright? _playwright;
    private IBrowser? _browser;

    /// <summary>Whether the render page has been built (readiness).</summary>
    public bool PagesAvailable => File.Exists(Path.Combine(_options.PagesPath, "render.html"));

    /// <summary>Renders the CV document (CVMaker JSON) and returns the PDF and its page count.</summary>
    public async Task<(byte[] Pdf, int Pages)> RenderAsync(string document, CancellationToken cancellationToken)
    {
        await _slots.WaitAsync(cancellationToken);
        try
        {
            var browser = await BrowserAsync(cancellationToken);
            var context = await browser.NewContextAsync(new BrowserNewContextOptions
            {
                // No storage, downloads or permissions carried between documents.
                AcceptDownloads = false,
                ServiceWorkers = ServiceWorkerPolicy.Block,
            });
            try
            {
                // Playwright's calls take no cancellation token, and a script or a print can hang: closing the
                // context ends whatever still runs in it, so the time limit holds and the slot is freed.
                await using var abort = cancellationToken.Register(() => _ = CloseQuietlyAsync(context));
                return await PrintAsync(context, document);
            }
            catch (PlaywrightException) when (cancellationToken.IsCancellationRequested)
            {
                throw new OperationCanceledException(cancellationToken);
            }
            finally
            {
                await CloseQuietlyAsync(context);
            }
        }
        finally
        {
            _slots.Release();
        }
    }

    private async Task<(byte[] Pdf, int Pages)> PrintAsync(IBrowserContext context, string document)
    {
        await context.RouteAsync("**/*", ServePageFilesOnlyAsync);

        var page = await context.NewPageAsync();
        page.SetDefaultTimeout(_options.TimeoutSeconds * 1000);
        await page.GotoAsync($"{PageOrigin}/render.html?mode=document");
        await page.WaitForFunctionAsync("() => typeof window.jmacRenderDocument === 'function'");

        int pages;
        try
        {
            pages = await page.EvaluateAsync<int>("json => window.jmacRenderDocument(json)", document);
        }
        catch (PlaywrightException)
        {
            var reason = await page.EvaluateAsync<string?>("() => document.body.dataset.error ?? null");
            if (reason is not null)
            {
                throw new InvalidCvDocumentException(reason);
            }

            throw;
        }

        var pdf = await page.PdfAsync(new PagePdfOptions
        {
            Format = "A4",
            PrintBackground = true,
            PreferCSSPageSize = true,
        });
        return (pdf, pages);
    }

    private static async Task CloseQuietlyAsync(IBrowserContext context)
    {
        try
        {
            await context.CloseAsync();
        }
        catch (PlaywrightException)
        {
            // Already closed, or the browser is gone (it is started again for the next document).
        }
    }

    public async ValueTask DisposeAsync()
    {
        if (_browser is not null)
        {
            await _browser.DisposeAsync();
        }

        _playwright?.Dispose();
        _slots.Dispose();
        _start.Dispose();
    }

    private async Task<IBrowser> BrowserAsync(CancellationToken cancellationToken)
    {
        if (_browser is { IsConnected: true } running)
        {
            return running;
        }

        await _start.WaitAsync(cancellationToken);
        try
        {
            if (_browser is { IsConnected: true } started)
            {
                return started;
            }

            if (_browser is not null)
            {
                LogRestart(logger);
                await _browser.DisposeAsync();
            }

            _playwright ??= await Playwright.CreateAsync();
            _browser = await _playwright.Chromium.LaunchAsync(new BrowserTypeLaunchOptions
            {
                Headless = true,
                // A second wall behind the request interception: no host name resolves at all.
                Args = ["--host-resolver-rules=MAP * ~NOTFOUND"],
            });
            return _browser;
        }
        finally
        {
            _start.Release();
        }
    }

    private async Task ServePageFilesOnlyAsync(IRoute route)
    {
        var file = PageFile(route.Request.Url);
        if (file is null)
        {
            LogBlocked(logger, route.Request.Url.Split('?')[0]);
            await route.AbortAsync("blockedbyclient");
            return;
        }

        await route.FulfillAsync(new RouteFulfillOptions { Path = file });
    }

    /// <summary>The file of the built web app a request asks for, or null for anything outside it.</summary>
    internal string? PageFile(string url)
    {
        if (!url.StartsWith(PageOrigin + "/", StringComparison.Ordinal) || !Uri.TryCreate(url, UriKind.Absolute, out var uri))
        {
            return null;
        }

        var root = Path.GetFullPath(_options.PagesPath);
        var relative = Uri.UnescapeDataString(uri.AbsolutePath).TrimStart('/');
        var path = Path.GetFullPath(Path.Combine(root, relative));
        var inside = path.StartsWith(root.TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar, StringComparison.Ordinal);
        return inside && File.Exists(path) ? path : null;
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "The browser was gone; starting it again.")]
    private static partial void LogRestart(ILogger logger);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Blocked a request of the render page to {Url}.")]
    private static partial void LogBlocked(ILogger logger, string url);
}
