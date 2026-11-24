using Jmac.Api.Local;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;

namespace Jmac.Api.IntegrationTests.Infrastructure;

/// <summary>
/// Boots the real API in the <c>Local</c> environment without any Entra or test-token overrides,
/// sharing only the container database and storage already migrated by <see cref="ApiFactory"/>.
/// </summary>
internal sealed class LocalApiFactory(ApiFactory shared, string dataDirectory, IReadOnlyDictionary<string, string>? settings = null)
    : WebApplicationFactory<Program>
{
    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment(LocalEnvironment.EnvironmentName);
        builder.UseSetting("Local:DataDirectory", dataDirectory);
        builder.UseSetting("Database:MigrateOnStartup", "false");
        builder.UseSetting("ConnectionStrings:jmacdb", shared.AppConnectionString);
        builder.UseSetting("ConnectionStrings:jmacdb-migrations", shared.AdminConnectionString);
        builder.UseSetting("ConnectionStrings:blobs", shared.BlobsConnectionString);
        builder.UseSetting("PdfRenderer:BaseUrl", shared.PdfRenderer.Url);
        foreach (var (key, value) in settings ?? new Dictionary<string, string>())
        {
            builder.UseSetting(key, value);
        }
    }
}
