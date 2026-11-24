using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Jmac.Modules.Cv.Features;
using Jmac.SharedKernel.Results;
using Microsoft.Extensions.Options;

namespace Jmac.Api.Pdf;

/// <summary>The render page refused the CV document (not the CVMaker schema).</summary>
public sealed class InvalidDocumentException(string reason) : Exception(reason)
{
    public string Reason { get; } = reason;
}

/// <summary>Settings of the PDF renderer that uses the browser installed on this computer (section <c>PdfRenderer</c>).</summary>
public sealed class InstalledBrowserPdfOptions
{
    public const string SectionName = "PdfRenderer";
    public const string InstalledBrowserMode = "InstalledBrowser";

    /// <summary><c>Service</c> (default: the Jmac.PdfRenderer service) or <c>InstalledBrowser</c> (the local edition).</summary>
    public string Mode { get; set; } = "Service";

    /// <summary>The browser program; empty: the installed Microsoft Edge, else Google Chrome.</summary>
    public string? BrowserPath { get; set; }

    /// <summary>The built web app holding <c>render.html</c>; empty: the web app the API serves (<c>WebApp:RootPath</c>, else <c>wwwroot</c>).</summary>
    public string? PagesPath { get; set; }

    /// <summary>The longest one document may take, including the wait for a free slot and the browser's start.</summary>
    public int RenderTimeoutSeconds { get; set; } = 30;

    /// <summary>Documents printed at the same time (each in its own browser context).</summary>
    public int MaxConcurrency { get; set; } = 2;

    /// <summary>The browser is closed after this long without documents (it takes memory while it runs).</summary>
    public int IdleSeconds { get; set; } = 120;

    /// <summary>The largest CV document accepted (a photo is embedded as a data URL).</summary>
    public int MaxDocumentBytes { get; set; } = 8 * 1024 * 1024;

    public static bool IsEnabled(IConfiguration configuration) =>
        string.Equals(configuration[$"{SectionName}:{nameof(Mode)}"], InstalledBrowserMode, StringComparison.OrdinalIgnoreCase);
}

/// <summary>
/// Prints CV documents to PDF with the browser already installed on this computer (Edge, else Chrome) through the
/// DevTools protocol — nothing is downloaded or shipped. Each document gets a fresh browser context that sees only
/// the built render page: its files are served from the web app folder by request interception and every other
/// request is refused, and no host name resolves at all. Every document has a hard time limit; a browser that
/// does not answer in time is killed and started again for the next document.
/// </summary>
internal sealed partial class InstalledBrowserPdfRenderer(
    IOptions<InstalledBrowserPdfOptions> options,
    IConfiguration configuration,
    IHostEnvironment environment,
    ILogger<InstalledBrowserPdfRenderer> logger) : IPdfRenderer, IAsyncDisposable
{
    /// <summary>The made-up origin of the render page inside the browser; it never reaches the network.</summary>
    internal const string PageOrigin = "https://render.invalid";

    private static readonly TimeSpan StartTimeout = TimeSpan.FromSeconds(20);

    private readonly InstalledBrowserPdfOptions _options = options.Value;
    private readonly SemaphoreSlim _slots = new(Math.Max(1, options.Value.MaxConcurrency));
    private readonly SemaphoreSlim _start = new(1, 1);
    private readonly Lock _idleLock = new();
    private Browser? _browser;
    private Timer? _idle;
    private int _active;
    private int _disposed;

    public async Task<Result<byte[]>> RenderAsync(string content, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(content);
        if (Encoding.UTF8.GetByteCount(content) > _options.MaxDocumentBytes || !IsJsonObject(content))
        {
            return Unprintable();
        }

        if (PagesPath() is not { } pages)
        {
            LogNoPages(logger);
            return Unavailable();
        }

        if (FindBrowser() is not { } program)
        {
            LogNoBrowser(logger);
            return Unavailable();
        }

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(_options.RenderTimeoutSeconds));
        Interlocked.Increment(ref _active);
        try
        {
            await _slots.WaitAsync(timeout.Token);
            try
            {
                var browser = await BrowserAsync(program, timeout.Token);
                return await PrintAsync(browser, pages, content, timeout.Token);
            }
            finally
            {
                _slots.Release();
            }
        }
        catch (InvalidDocumentException invalid)
        {
            LogInvalid(logger, invalid.Reason);
            return Unprintable();
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            // A hung page or browser: kill it, so the next document starts a fresh one.
            LogTimedOut(logger, _options.RenderTimeoutSeconds);
            await StopBrowserAsync();
            return Unavailable();
        }
        // FormatException covers a damaged DevToolsActivePort file (UriFormatException derives from it).
        catch (Exception failure) when (failure is DevToolsException or IOException or Win32Exception or System.Net.WebSockets.WebSocketException or InvalidOperationException or FormatException)
        {
            LogFailed(logger, failure);
            await StopBrowserAsync();
            return Unavailable();
        }
        finally
        {
            if (Interlocked.Decrement(ref _active) == 0)
            {
                ScheduleIdleStop();
            }
        }
    }

    private async Task<Result<byte[]>> PrintAsync(Browser browser, string pages, string content, CancellationToken cancellationToken)
    {
        var devTools = browser.DevTools;
        var contextId = (await devTools.SendAsync("Target.createBrowserContext", new JsonObject { ["disposeOnDetach"] = true }, null, cancellationToken))?["browserContextId"]?.GetValue<string>()
            ?? throw new DevToolsException("No browser context.");
        try
        {
            var targetId = (await devTools.SendAsync("Target.createTarget", new JsonObject { ["url"] = "about:blank", ["browserContextId"] = contextId }, null, cancellationToken))?["targetId"]?.GetValue<string>()
                ?? throw new DevToolsException("No page.");
            var session = (await devTools.SendAsync("Target.attachToTarget", new JsonObject { ["targetId"] = targetId, ["flatten"] = true }, null, cancellationToken))?["sessionId"]?.GetValue<string>()
                ?? throw new DevToolsException("No session.");

            void Intercept(string? sessionId, string method, JsonNode? parameters)
            {
                if (sessionId == session && method == "Fetch.requestPaused" && parameters is not null)
                {
                    _ = ServePageFilesOnlyAsync(devTools, session, pages, parameters);
                }
            }

            devTools.EventReceived += Intercept;
            try
            {
                await devTools.SendAsync("Fetch.enable", new JsonObject { ["patterns"] = new JsonArray(new JsonObject { ["urlPattern"] = "*" }) }, session, cancellationToken);
                await devTools.SendAsync("Page.navigate", new JsonObject { ["url"] = $"{PageOrigin}/render.html?mode=document" }, session, cancellationToken);
                while (!await EvaluateAsync<bool>(devTools, session, "typeof window.jmacRenderDocument === 'function'", cancellationToken))
                {
                    await Task.Delay(50, cancellationToken);
                }

                // The renderer takes the document as a JSON string, like an import.
                var call = $"window.jmacRenderDocument({JsonSerializer.Serialize(content)})";
                var rendered = await devTools.SendAsync("Runtime.evaluate", new JsonObject { ["expression"] = call, ["awaitPromise"] = true, ["returnByValue"] = true }, session, cancellationToken);
                if (rendered?["exceptionDetails"] is not null)
                {
                    var reason = await EvaluateAsync<string?>(devTools, session, "document.body.dataset.error ?? null", cancellationToken);
                    throw reason is not null ? new InvalidDocumentException(reason) : new DevToolsException("The render page failed.");
                }

                var printed = await devTools.SendAsync(
                    "Page.printToPDF",
                    new JsonObject
                    {
                        ["printBackground"] = true,
                        ["preferCSSPageSize"] = true,
                        ["paperWidth"] = 8.27,
                        ["paperHeight"] = 11.69,
                        ["marginTop"] = 0,
                        ["marginBottom"] = 0,
                        ["marginLeft"] = 0,
                        ["marginRight"] = 0,
                    },
                    session,
                    cancellationToken);
                return Convert.FromBase64String(printed?["data"]?.GetValue<string>() ?? throw new DevToolsException("No PDF."));
            }
            finally
            {
                devTools.EventReceived -= Intercept;
            }
        }
        finally
        {
            // Not the document's token: the context must go even when the document ran out of time.
            using var cleanup = new CancellationTokenSource(TimeSpan.FromSeconds(5));
            try
            {
                await devTools.SendAsync("Target.disposeBrowserContext", new JsonObject { ["browserContextId"] = contextId }, null, cleanup.Token);
            }
            catch (Exception exception) when (exception is DevToolsException or OperationCanceledException)
            {
                // The browser is gone or stuck; it is killed and started again.
            }
        }
    }

    private static async Task<T> EvaluateAsync<T>(DevToolsConnection devTools, string session, string expression, CancellationToken cancellationToken)
    {
        var answer = await devTools.SendAsync("Runtime.evaluate", new JsonObject { ["expression"] = expression, ["returnByValue"] = true }, session, cancellationToken);
        var value = answer?["result"]?["value"];
        return value is null ? default! : value.GetValue<T>();
    }

    /// <summary>Serves only the built web app's files under the made-up origin; every other request is refused.</summary>
    private async Task ServePageFilesOnlyAsync(DevToolsConnection devTools, string session, string pages, JsonNode paused)
    {
        var requestId = paused["requestId"]?.GetValue<string>();
        var url = paused["request"]?["url"]?.GetValue<string>() ?? string.Empty;
        if (requestId is null)
        {
            return;
        }

        try
        {
            using var answer = new CancellationTokenSource(TimeSpan.FromSeconds(10));
            if (PageFile(pages, url) is { } file)
            {
                var body = Convert.ToBase64String(await File.ReadAllBytesAsync(file, answer.Token));
                await devTools.SendAsync(
                    "Fetch.fulfillRequest",
                    new JsonObject
                    {
                        ["requestId"] = requestId,
                        ["responseCode"] = 200,
                        ["responseHeaders"] = new JsonArray(new JsonObject { ["name"] = "Content-Type", ["value"] = ContentType(file) }),
                        ["body"] = body,
                    },
                    session,
                    answer.Token);
                return;
            }

            LogBlocked(logger, url.Split('?')[0]);
            await devTools.SendAsync("Fetch.failRequest", new JsonObject { ["requestId"] = requestId, ["errorReason"] = "BlockedByClient" }, session, answer.Token);
        }
        catch (Exception exception) when (exception is DevToolsException or OperationCanceledException or IOException)
        {
            // The context is closing (time limit or done); nothing waits for this request any more.
        }
    }

    /// <summary>The file of the built web app a request asks for, or null for anything outside it.</summary>
    internal static string? PageFile(string pages, string url)
    {
        if (!url.StartsWith(PageOrigin + "/", StringComparison.Ordinal) || !Uri.TryCreate(url, UriKind.Absolute, out var uri))
        {
            return null;
        }

        var root = Path.GetFullPath(pages);
        var relative = Uri.UnescapeDataString(uri.AbsolutePath).TrimStart('/');
        var path = Path.GetFullPath(Path.Combine(root, relative));
        var inside = path.StartsWith(root.TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);
        return inside && File.Exists(path) ? path : null;
    }

    private static string ContentType(string file) => Path.GetExtension(file).ToLowerInvariant() switch
    {
        ".html" => "text/html; charset=utf-8",
        ".js" or ".mjs" => "text/javascript; charset=utf-8",
        ".css" => "text/css; charset=utf-8",
        ".json" => "application/json",
        ".svg" => "image/svg+xml",
        ".png" => "image/png",
        ".woff2" => "font/woff2",
        ".woff" => "font/woff",
        _ => "application/octet-stream",
    };

    private static bool IsJsonObject(string content)
    {
        try
        {
            using var parsed = JsonDocument.Parse(content);
            return parsed.RootElement.ValueKind == JsonValueKind.Object;
        }
        catch (JsonException)
        {
            return false;
        }
    }

    internal string? PagesPath()
    {
        var configured = _options.PagesPath;
        if (string.IsNullOrWhiteSpace(configured))
        {
            configured = configuration["WebApp:RootPath"];
        }

        var root = Path.GetFullPath(string.IsNullOrWhiteSpace(configured) ? "wwwroot" : configured, environment.ContentRootPath);
        return File.Exists(Path.Combine(root, "render.html")) ? root : null;
    }

    /// <summary>The configured browser, else the installed Microsoft Edge, else Google Chrome.</summary>
    internal string? FindBrowser()
    {
        if (!string.IsNullOrWhiteSpace(_options.BrowserPath))
        {
            return File.Exists(_options.BrowserPath) ? _options.BrowserPath : null;
        }

        string[] candidates;
        if (OperatingSystem.IsWindows())
        {
            candidates =
            [
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), "Microsoft", "Edge", "Application", "msedge.exe"),
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Microsoft", "Edge", "Application", "msedge.exe"),
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Google", "Chrome", "Application", "chrome.exe"),
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), "Google", "Chrome", "Application", "chrome.exe"),
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Google", "Chrome", "Application", "chrome.exe"),
            ];
        }
        else if (OperatingSystem.IsMacOS())
        {
            candidates = ["/Applications/Microsoft Edge.app/Contents/MacOS/Microsoft Edge", "/Applications/Google Chrome.app/Contents/MacOS/Google Chrome"];
        }
        else
        {
            candidates = ["/usr/bin/microsoft-edge", "/usr/bin/google-chrome", "/usr/bin/chromium"];
        }

        return candidates.FirstOrDefault(File.Exists);
    }

    private async Task<Browser> BrowserAsync(string program, CancellationToken cancellationToken)
    {
        if (_browser is { IsAlive: true } running)
        {
            return running;
        }

        await _start.WaitAsync(cancellationToken);
        try
        {
            if (_browser is { IsAlive: true } started)
            {
                return started;
            }

            if (_browser is not null)
            {
                LogRestart(logger);
                await _browser.DisposeAsync();
                _browser = null;
            }

            using var startLimit = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            startLimit.CancelAfter(StartTimeout);
            _browser = await Browser.StartAsync(program, startLimit.Token);
            return _browser;
        }
        finally
        {
            _start.Release();
        }
    }

    private async Task StopBrowserAsync(bool onlyWhenIdle = false)
    {
        await _start.WaitAsync();
        try
        {
            // Checked again under the start lock: a document that began after the timer fired keeps its browser.
            if (onlyWhenIdle && (Volatile.Read(ref _active) > 0 || Volatile.Read(ref _disposed) == 1))
            {
                return;
            }

            if (_browser is not null)
            {
                await _browser.DisposeAsync();
                _browser = null;
            }
        }
        finally
        {
            _start.Release();
        }
    }

    private void ScheduleIdleStop()
    {
        lock (_idleLock)
        {
            if (Volatile.Read(ref _disposed) == 1)
            {
                return;
            }

            _idle ??= new Timer(_ => StopIdleBrowser());
            _idle.Change(TimeSpan.FromSeconds(Math.Max(1, _options.IdleSeconds)), Timeout.InfiniteTimeSpan);
        }
    }

    /// <summary>The idle timer's work: nothing may escape a timer callback (it would end the process).</summary>
    private void StopIdleBrowser()
    {
        try
        {
            StopBrowserAsync(onlyWhenIdle: true).GetAwaiter().GetResult();
        }
        catch (ObjectDisposedException)
        {
            // The renderer is being disposed; it stops the browser itself.
        }
        catch (Exception failure) when (failure is DevToolsException or IOException or Win32Exception or InvalidOperationException)
        {
            LogIdleStopFailed(logger, failure);
        }
    }

    /// <summary>True while a browser process is running (tests).</summary>
    internal bool BrowserRunning => _browser is { IsAlive: true };

    private static Error Unavailable() =>
        Error.Unavailable("pdf_unavailable", "The PDF could not be made right now. Try again in a minute.", TimeSpan.FromSeconds(30));

    private static Error Unprintable() =>
        Error.Unprocessable("cv_content_unprintable", "The CV content cannot be printed. Open it in the editor and save it again.");

    public async ValueTask DisposeAsync()
    {
        // Registered as itself and as IPdfRenderer, so the container disposes it twice.
        if (Interlocked.Exchange(ref _disposed, 1) == 1)
        {
            return;
        }

        lock (_idleLock)
        {
            _idle?.Dispose();
            _idle = null;
        }

        if (_browser is { } browser)
        {
            _browser = null;
            await browser.DisposeAsync();
        }

        _slots.Dispose();
        _start.Dispose();
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "No browser to print PDFs with: install Microsoft Edge or Google Chrome, or set PdfRenderer:BrowserPath.")]
    private static partial void LogNoBrowser(ILogger logger);

    [LoggerMessage(Level = LogLevel.Warning, Message = "The built web app with render.html was not found; PDFs cannot be printed.")]
    private static partial void LogNoPages(ILogger logger);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Printing a PDF took longer than {Seconds} s; the browser was stopped.")]
    private static partial void LogTimedOut(ILogger logger, int seconds);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Printing a PDF failed; the browser was stopped.")]
    private static partial void LogFailed(ILogger logger, Exception exception);

    [LoggerMessage(Level = LogLevel.Information, Message = "The CV document cannot be printed: {Reason}.")]
    private static partial void LogInvalid(ILogger logger, string reason);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Closing the idle PDF browser failed.")]
    private static partial void LogIdleStopFailed(ILogger logger, Exception exception);

    [LoggerMessage(Level = LogLevel.Warning, Message = "The browser was gone; starting it again.")]
    private static partial void LogRestart(ILogger logger);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Blocked a request of the render page to {Url}.")]
    private static partial void LogBlocked(ILogger logger, string url);

    /// <summary>One headless browser process with its own throw-away profile and its DevTools connection.</summary>
    private sealed class Browser : IAsyncDisposable
    {
        private readonly Process _process;
        private readonly string _profile;

        private Browser(Process process, string profile, DevToolsConnection devTools)
        {
            _process = process;
            _profile = profile;
            DevTools = devTools;
        }

        public DevToolsConnection DevTools { get; }

        public bool IsAlive => !_process.HasExited && DevTools.IsOpen;

        public static async Task<Browser> StartAsync(string program, CancellationToken cancellationToken)
        {
            var profile = Directory.CreateTempSubdirectory("jmac-pdf-browser-").FullName;
            var info = new ProcessStartInfo(program) { UseShellExecute = false, CreateNoWindow = true };
            foreach (var argument in new[]
            {
                "--headless=new",
                "--remote-debugging-port=0",
                $"--user-data-dir={profile}",
                "--no-first-run",
                "--no-default-browser-check",
                "--disable-extensions",
                "--disable-sync",
                "--disable-background-networking",
                "--disable-component-update",
                "--mute-audio",
                // A second wall behind the request interception: no host name resolves at all.
                "--host-resolver-rules=MAP * ~NOTFOUND",
                "about:blank",
            })
            {
                info.ArgumentList.Add(argument);
            }

            var process = Process.Start(info) ?? throw new InvalidOperationException("The browser did not start.");
            try
            {
                // The browser writes its DevTools port and path into the profile once it listens.
                var portFile = Path.Combine(profile, "DevToolsActivePort");
                string[]? lines = null;
                while (lines is not { Length: >= 2 })
                {
                    if (process.HasExited)
                    {
                        throw new InvalidOperationException($"The browser exited with {process.ExitCode}.");
                    }

                    await Task.Delay(50, cancellationToken);
                    if (File.Exists(portFile))
                    {
                        try
                        {
                            lines = await File.ReadAllLinesAsync(portFile, cancellationToken);
                        }
                        catch (IOException)
                        {
                            // Still being written.
                        }
                    }
                }

                var address = new Uri(string.Create(CultureInfo.InvariantCulture, $"ws://127.0.0.1:{int.Parse(lines[0], CultureInfo.InvariantCulture)}{lines[1]}"));
                return new Browser(process, profile, await DevToolsConnection.ConnectAsync(address, cancellationToken));
            }
            catch
            {
                Kill(process);
                process.Dispose();
                DeleteQuietly(profile);
                throw;
            }
        }

        public async ValueTask DisposeAsync()
        {
            await DevTools.DisposeAsync();
            Kill(_process);
            _process.Dispose();
            DeleteQuietly(_profile);
        }

        private static void Kill(Process process)
        {
            try
            {
                if (!process.HasExited)
                {
                    process.Kill(entireProcessTree: true);
                    process.WaitForExit(5000);
                }
            }
            catch (Exception exception) when (exception is InvalidOperationException or Win32Exception)
            {
                // Already gone.
            }
        }

        private static void DeleteQuietly(string directory)
        {
            for (var attempt = 0; attempt < 5; attempt++)
            {
                try
                {
                    Directory.Delete(directory, recursive: true);
                    return;
                }
                catch (DirectoryNotFoundException)
                {
                    return;
                }
                catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
                {
                    // The browser may still hold files for a moment after it exits.
                    Thread.Sleep(200);
                }
            }
        }
    }
}

/// <summary>Registration of the installed-browser PDF renderer (replaces the renderer service's client).</summary>
internal static class InstalledBrowserPdfExtensions
{
    public static IHostApplicationBuilder AddInstalledBrowserPdf(this IHostApplicationBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        if (!InstalledBrowserPdfOptions.IsEnabled(builder.Configuration))
        {
            return builder;
        }

        builder.Services.AddOptions<InstalledBrowserPdfOptions>().Bind(builder.Configuration.GetSection(InstalledBrowserPdfOptions.SectionName));
        builder.Services.AddSingleton<InstalledBrowserPdfRenderer>();
        // Registered after the Cv module: the last IPdfRenderer wins over the renderer service's client.
        builder.Services.AddSingleton<IPdfRenderer>(services => services.GetRequiredService<InstalledBrowserPdfRenderer>());
        return builder;
    }
}
