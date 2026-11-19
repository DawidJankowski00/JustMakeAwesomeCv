var builder = DistributedApplication.CreateBuilder(args);

// SQL Server 2025 matches the Azure SQL feature set used later (json, VECTOR, RLS, full-text).
var sql = builder.AddSqlServer("sql")
    .WithImageTag("2025-latest")
    .WithDataVolume()
    .WithLifetime(ContainerLifetime.Persistent);

var database = sql.AddDatabase("jmacdb");

var api = builder.AddDotnetProject("api", "../Jmac.Api/Jmac.Api.csproj")
    .WithReference(database)
    .WaitFor(database)
    .WithExternalHttpEndpoints();

builder.AddViteApp("web", "../../../apps/web")
    .WithPnpm()
    .WithReference(api)
    .WaitFor(api);

await builder.Build().RunAsync();
