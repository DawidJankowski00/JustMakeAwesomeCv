using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;

namespace Jmac.PdfRenderer.IntegrationTests;

/// <summary>
/// The renderer with real headless Chromium and the built web app (<c>apps/web/dist</c>: run
/// <c>pnpm turbo run build --filter @jmac/web</c> first). The browser comes from Playwright's cache
/// (<c>dotnet Jmac.PdfRenderer.dll --install-browser</c>).
/// </summary>
public sealed class RendererFactory : WebApplicationFactory<Program>
{
    public static string PagesPath { get; } = Path.Combine(RepositoryRoot(), "apps", "web", "dist");

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        if (!File.Exists(Path.Combine(PagesPath, "render.html")))
        {
            throw new InvalidOperationException($"Build the web app first: {PagesPath} has no render.html.");
        }

        builder.UseEnvironment("Testing");
        builder.UseSetting("Renderer:PagesPath", PagesPath);
        builder.UseSetting("Renderer:MaxDocumentBytes", "2000000");
    }

    private static string RepositoryRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "JustMakeAwsomeCv.slnx")))
        {
            directory = directory.Parent;
        }

        return directory?.FullName ?? throw new InvalidOperationException("The repository root was not found.");
    }
}
