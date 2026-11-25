using Jmac.SharedKernel.Local;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;

namespace Jmac.Infrastructure.Files;

public static class FileStorageExtensions
{
    private const string LocalEnvironmentName = "Local";

    /// <summary>
    /// Resolves the root directory for <see cref="LocalFileStorage"/>. Only the <c>Local</c> environment may
    /// fall back to <see cref="LocalDataPaths.DefaultDataDirectory"/>; all other environments (development,
    /// tests, build-time OpenAPI generation) use an explicit <c>Storage:RootPath</c> or a temporary folder so
    /// they never write into the user's real data folder.
    /// </summary>
    public static string ResolveRootPath(IConfiguration configuration, IHostEnvironment environment)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        ArgumentNullException.ThrowIfNull(environment);

        var configuredRoot = configuration[$"{LocalStorageOptions.SectionName}:{nameof(LocalStorageOptions.RootPath)}"];
        if (!string.IsNullOrWhiteSpace(configuredRoot))
        {
            return Path.GetFullPath(configuredRoot);
        }

        var localDataDirectory = configuration["Local:DataDirectory"];
        if (!string.IsNullOrWhiteSpace(localDataDirectory))
        {
            return Path.GetFullPath(Path.Combine(LocalDataPaths.ServerDirectory(localDataDirectory), "files"));
        }

        if (environment.IsEnvironment(LocalEnvironmentName))
        {
            return Path.GetFullPath(Path.Combine(LocalDataPaths.ServerDirectory(LocalDataPaths.DefaultDataDirectory()), "files"));
        }

        return Path.GetFullPath(Path.Combine(Path.GetTempPath(), "jmac-dev", "files"));
    }

    /// <summary>
    /// Registers <see cref="LocalFileStorage"/> as <see cref="IFileStorage"/>.
    /// </summary>
    public static IHostApplicationBuilder AddFileStorage(this IHostApplicationBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        builder.Services.TryAddSingleton(TimeProvider.System);

        var section = builder.Configuration.GetSection(LocalStorageOptions.SectionName);
        var localOptions = new LocalStorageOptions
        {
            RootPath = ResolveRootPath(builder.Configuration, builder.Environment),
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
