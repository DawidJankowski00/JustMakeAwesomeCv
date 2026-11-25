using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Http;
using Microsoft.Extensions.Options;

namespace Jmac.Desktop.Infrastructure.IntegrationTests;

/// <summary>
/// Routes the app's HTTP clients (including <c>FilesClient.StorageClient</c>) to the in-process test API server.
/// </summary>
internal sealed class ApiServerHandlers(TestServer server, bool includeStorage = true) : IConfigureNamedOptions<HttpClientFactoryOptions>
{
    public void Configure(string? name, HttpClientFactoryOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        if (includeStorage || name is not null)
        {
            options.HttpMessageHandlerBuilderActions.Add(handler => handler.PrimaryHandler = server.CreateHandler());
        }
    }

    public void Configure(HttpClientFactoryOptions options) => Configure(Options.DefaultName, options);
}
