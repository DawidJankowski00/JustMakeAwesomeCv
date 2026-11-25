using System.Security.Cryptography;
using Jmac.SharedKernel.Local;

namespace Jmac.SharedKernel.Tests;

public sealed class LocalClientSecretTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("jmac-secret-").FullName;

    [Fact]
    public void A_protected_secret_reads_back_as_base64()
    {
        var raw = RandomNumberGenerator.GetBytes(LocalClientSecret.ByteLength);
        var path = Write(LocalClientSecret.Protect(raw));

        Assert.Equal(Convert.ToBase64String(raw), LocalClientSecret.TryReadBase64(path));
        if (OperatingSystem.IsWindows())
        {
            Assert.NotEqual(raw, File.ReadAllBytes(path));
        }
    }

    [Fact]
    public void A_missing_damaged_or_wrong_sized_file_is_no_secret()
    {
        Assert.Null(LocalClientSecret.TryReadBase64(Path.Combine(_folder, "missing.key")));
        Assert.Null(LocalClientSecret.TryReadBase64(Write(LocalClientSecret.Protect(new byte[16]))));
        if (OperatingSystem.IsWindows())
        {
            Assert.Null(LocalClientSecret.TryReadBase64(Write(RandomNumberGenerator.GetBytes(64))));
        }
    }

    [Fact]
    public void The_key_lives_in_the_server_folder_of_the_data_directory() =>
        Assert.Equal(Path.Combine("data", "server", "local-client.key"), LocalDataPaths.ClientKeyPath("data"));

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    private string Write(byte[] content)
    {
        var path = Path.Combine(_folder, $"{Guid.NewGuid():N}.key");
        File.WriteAllBytes(path, content);
        return path;
    }
}
