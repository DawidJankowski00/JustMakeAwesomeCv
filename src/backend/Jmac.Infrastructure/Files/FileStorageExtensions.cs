using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;

namespace Jmac.Infrastructure.Files;

public static class FileStorageExtensions
{
    /// <summary>
    /// Registers <see cref="IFileStorage"/> on top of a <c>BlobServiceClient</c> registered by the host. When
    /// <c>Storage:EnsureContainer</c> is true (development, tests), the container is created at start-up.
    /// </summary>
    public static IHostApplicationBuilder AddFileStorage(this IHostApplicationBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        builder.Services.TryAddSingleton(TimeProvider.System);
        builder.Services.TryAddSingleton<BlobFileStorage>();
        builder.Services.TryAddSingleton<IFileStorage>(sp => sp.GetRequiredService<BlobFileStorage>());

        if (bool.TryParse(builder.Configuration["Storage:EnsureContainer"], out var ensure) && ensure)
        {
            builder.Services.AddHostedService<ContainerInitializer>();
        }

        return builder;
    }

    private sealed class ContainerInitializer(BlobFileStorage storage) : IHostedService
    {
        public Task StartAsync(CancellationToken cancellationToken) => storage.EnsureContainerAsync(cancellationToken);

        public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
    }
}
