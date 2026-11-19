using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;

namespace Jmac.Infrastructure.Files;

public static class FileStorageExtensions
{
    /// <summary>
    /// Registers <see cref="IFileStorage"/> on top of a <c>BlobServiceClient</c> registered by the host. When
    /// <c>Storage:EnsureContainer</c> is true (development, tests), the container is created at start-up, and
    /// <c>Storage:CorsOrigins</c> (development) allows browser uploads to the local emulator.
    /// </summary>
    public static IHostApplicationBuilder AddFileStorage(this IHostApplicationBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        builder.Services.TryAddSingleton(TimeProvider.System);
        builder.Services.TryAddSingleton<BlobFileStorage>();
        builder.Services.TryAddSingleton<IFileStorage>(sp => sp.GetRequiredService<BlobFileStorage>());

        if (bool.TryParse(builder.Configuration["Storage:EnsureContainer"], out var ensure) && ensure)
        {
            var corsOrigins = builder.Configuration.GetSection("Storage:CorsOrigins").GetChildren()
                .Select(origin => origin.Value).OfType<string>().ToArray();
            builder.Services.AddHostedService(sp => new ContainerInitializer(sp.GetRequiredService<BlobFileStorage>(), corsOrigins));
        }

        return builder;
    }

    private sealed class ContainerInitializer(BlobFileStorage storage, string[] corsOrigins) : IHostedService
    {
        public async Task StartAsync(CancellationToken cancellationToken)
        {
            await storage.EnsureContainerAsync(cancellationToken);
            if (corsOrigins.Length > 0)
            {
                await storage.ConfigureCorsAsync(corsOrigins, cancellationToken);
            }
        }

        public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
    }
}
