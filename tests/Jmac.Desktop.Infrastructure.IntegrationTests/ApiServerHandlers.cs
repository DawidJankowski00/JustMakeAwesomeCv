using Jmac.Desktop.Infrastructure.Api;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Http;
using Microsoft.Extensions.Options;

namespace Jmac.Desktop.Infrastructure.IntegrationTests;

/// <summary>
/// The app's API clients talk to the in-process API (applied after the clients' own setup); the storage client
/// keeps real HTTP, because the storage links point to Azurite.
/// </summary>
internal sealed class ApiServerHandlers(TestServer server) : IConfigureNamedOptions<HttpClientFactoryOptions>
{
    public void Configure(string? name, HttpClientFactoryOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        if (name != FilesClient.StorageClient)
        {
            options.HttpMessageHandlerBuilderActions.Add(handler => handler.PrimaryHandler = server.CreateHandler());
        }
    }

    public void Configure(HttpClientFactoryOptions options) => Configure(Options.DefaultName, options);
}
