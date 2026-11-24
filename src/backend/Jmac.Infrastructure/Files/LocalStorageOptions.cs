namespace Jmac.Infrastructure.Files;

/// <summary>Configuration for <see cref="LocalFileStorage"/> (section <c>Storage</c>).</summary>
public sealed class LocalStorageOptions
{
    public const string SectionName = "Storage";
    public const string LocalProviderName = "Local";

    /// <summary>Storage provider name: <c>Blob</c> (default) or <c>Local</c>.</summary>
    public string Provider { get; init; } = "Blob";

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

        string dataDir;
        if (OperatingSystem.IsWindows())
        {
            dataDir = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "Jmac.Desktop",
                "Jmac.Desktop",
                "Data");
        }
        else if (OperatingSystem.IsMacOS() || OperatingSystem.IsMacCatalyst())
        {
            dataDir = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
                "Library",
                "Application Support",
                "com.justmakeawsomecv.desktop");
        }
        else
        {
            dataDir = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "JustMakeAwsomeCv");
        }

        return Path.GetFullPath(Path.Combine(dataDir, "server", "files"));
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
