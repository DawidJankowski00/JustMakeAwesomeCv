var builder = DistributedApplication.CreateBuilder(args);

// SQL Server 2025 matches the Azure SQL feature set used later (json, VECTOR, RLS, full-text).
var sql = builder.AddSqlServer("sql")
    .WithImageTag("2025-latest")
    .WithDataVolume()
    .WithLifetime(ContainerLifetime.Persistent);

var database = sql.AddDatabase("jmacdb");

var blobs = builder.AddAzureStorage("storage")
    .RunAsEmulator(azurite => azurite.WithDataVolume().WithLifetime(ContainerLifetime.Persistent))
    .AddBlobs("blobs");

// Server-side PDFs: headless Chromium with the built render page of the web app (run
// `pnpm turbo run build --filter @jmac/web` once, and after changing templates).
var pdfRenderer = builder.AddDotnetProject("pdf-renderer", "../Jmac.PdfRenderer/Jmac.PdfRenderer.csproj")
    .WithEnvironment("Renderer__PagesPath", Path.GetFullPath(Path.Combine(builder.AppHostDirectory, "../../../apps/web/dist")));

var api = builder.AddDotnetProject("api", "../Jmac.Api/Jmac.Api.csproj")
    .WithReference(database)
    .WithReference(blobs)
    .WithReference(pdfRenderer)
    .WaitFor(database)
    .WaitFor(blobs)
    .WithExternalHttpEndpoints();

builder.AddViteApp("web", "../../../apps/web")
    .WithPnpm()
    .WithReference(api)
    .WaitFor(api);

await builder.Build().RunAsync();
