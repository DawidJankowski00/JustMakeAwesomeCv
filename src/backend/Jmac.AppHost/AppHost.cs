var builder = DistributedApplication.CreateBuilder(args);

// The API's database and local file store live next to the AppHost during development (git-ignored).
var dataDir = Path.GetFullPath(Path.Combine(builder.AppHostDirectory, ".data"));
var database = $"Data Source={Path.Combine(dataDir, "jmac.db")}";
var files = Path.Combine(dataDir, "files");

var api = builder.AddDotnetProject("api", "../Jmac.Api/Jmac.Api.csproj")
    .WithEnvironment("ConnectionStrings__jmacdb", database)
    .WithEnvironment("Storage__RootPath", files)
    .WithExternalHttpEndpoints();

builder.AddViteApp("web", "../../../apps/web")
    .WithPnpm()
    .WithReference(api)
    .WaitFor(api);

await builder.Build().RunAsync();
