using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;

namespace Jmac.Infrastructure.Files;

public static class FileStorageExtensions
{
    public static bool IsLocalStorage(IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        return string.Equals(
            configuration[$"{LocalStorageOptions.SectionName}:Provider"],
            LocalStorageOptions.LocalProviderName,
            StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Registers <see cref="IFileStorage"/>. When <c>Storage:Provider</c> is <c>Local</c>, uses
    /// <see cref="LocalFileStorage"/> on disk; otherwise uses <see cref="BlobFileStorage"/> on top of
    /// a <c>BlobServiceClient</c> registered by the host.
    /// </summary>
    public static IHostApplicationBuilder AddFileStorage(this IHostApplicationBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        builder.Services.TryAddSingleton(TimeProvider.System);

        if (IsLocalStorage(builder.Configuration))
        {
            var section = builder.Configuration.GetSection(LocalStorageOptions.SectionName);
            var rootPath = section[nameof(LocalStorageOptions.RootPath)];
            if (string.IsNullOrWhiteSpace(rootPath))
            {
                var localDataDirectory = builder.Configuration["Local:DataDirectory"];
                if (!string.IsNullOrWhiteSpace(localDataDirectory))
                {
                    rootPath = Path.Combine(localDataDirectory, "server", "files");
                }
            }

            var localOptions = new LocalStorageOptions
            {
                Provider = section[nameof(LocalStorageOptions.Provider)] ?? LocalStorageOptions.LocalProviderName,
                RootPath = rootPath,
                BaseUrl = section[nameof(LocalStorageOptions.BaseUrl)],
                SigningKeyPath = section[nameof(LocalStorageOptions.SigningKeyPath)],
            };
            builder.Services.TryAddSingleton(Microsoft.Extensions.Options.Options.Create(localOptions));
            builder.Services.TryAddSingleton<LocalStorageSigner>();
            builder.Services.TryAddSingleton<LocalFileStorage>();
            builder.Services.TryAddSingleton<IFileStorage>(sp => sp.GetRequiredService<LocalFileStorage>());
            return builder;
        }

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
