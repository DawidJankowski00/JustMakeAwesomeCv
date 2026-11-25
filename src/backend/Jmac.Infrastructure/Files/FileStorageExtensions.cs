using Jmac.SharedKernel.Local;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;

namespace Jmac.Infrastructure.Files;

public static class FileStorageExtensions
{
    /// <summary>
    /// Registers <see cref="LocalFileStorage"/> as <see cref="IFileStorage"/>.
    /// </summary>
    public static IHostApplicationBuilder AddFileStorage(this IHostApplicationBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        builder.Services.TryAddSingleton(TimeProvider.System);

        var section = builder.Configuration.GetSection(LocalStorageOptions.SectionName);
        var rootPath = section[nameof(LocalStorageOptions.RootPath)];
        if (string.IsNullOrWhiteSpace(rootPath))
        {
            var localDataDirectory = builder.Configuration["Local:DataDirectory"];
            if (!string.IsNullOrWhiteSpace(localDataDirectory))
            {
                rootPath = Path.Combine(LocalDataPaths.ServerDirectory(localDataDirectory), "files");
            }
        }

        var localOptions = new LocalStorageOptions
        {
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
}
