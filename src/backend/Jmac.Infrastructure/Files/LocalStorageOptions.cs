using Jmac.SharedKernel.Local;

namespace Jmac.Infrastructure.Files;

/// <summary>Configuration for <see cref="LocalFileStorage"/> (section <c>Storage</c>).</summary>
public sealed class LocalStorageOptions
{
    public const string SectionName = "Storage";

    /// <summary>Root directory where stored files live (e.g. <c>&lt;data&gt;/server/files</c>).</summary>
    public string? RootPath { get; init; }

    /// <summary>Optional explicit base URL for signed storage links; defaults to the current request host.</summary>
    public string? BaseUrl { get; init; }

    /// <summary>Optional explicit path for the Data Protection-protected HMAC signing key.</summary>
    public string? SigningKeyPath { get; init; }

    public string ResolveRootPath()
    {
        if (!string.IsNullOrWhiteSpace(RootPath))
        {
            return Path.GetFullPath(RootPath);
        }

        return Path.GetFullPath(Path.Combine(LocalDataPaths.ServerDirectory(LocalDataPaths.DefaultDataDirectory()), "files"));
    }

    public string ResolveSigningKeyPath()
    {
        if (!string.IsNullOrWhiteSpace(SigningKeyPath))
        {
            return Path.GetFullPath(SigningKeyPath);
        }

        var root = ResolveRootPath();
        var parent = Path.GetDirectoryName(root) ?? root;
        return Path.Combine(parent, "storage-signing.key");
    }
}
