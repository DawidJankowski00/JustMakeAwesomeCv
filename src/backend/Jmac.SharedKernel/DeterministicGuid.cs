using System.Security.Cryptography;
using System.Text;

namespace Jmac.SharedKernel;

/// <summary>
/// Name-based UUIDs (RFC 9562 version 5): the same namespace and name always give the same ID. Used for
/// seed data so IDs are stable across databases and migrations.
/// </summary>
public static class DeterministicGuid
{
    public static Guid Create(Guid namespaceId, string name)
    {
        ArgumentNullException.ThrowIfNull(name);

        Span<byte> namespaceBytes = stackalloc byte[16];
        namespaceId.TryWriteBytes(namespaceBytes, bigEndian: true, out _);
        var nameBytes = Encoding.UTF8.GetBytes(name);

        var buffer = new byte[16 + nameBytes.Length];
        namespaceBytes.CopyTo(buffer);
        nameBytes.CopyTo(buffer, 16);

#pragma warning disable CA5350, S4790 // SHA-1 is mandated by RFC 9562 for version 5 UUIDs; not used for security.
        var hash = SHA1.HashData(buffer);
#pragma warning restore CA5350, S4790

        hash[6] = (byte)((hash[6] & 0x0F) | 0x50);
        hash[8] = (byte)((hash[8] & 0x3F) | 0x80);
        return new Guid(hash.AsSpan(0, 16), bigEndian: true);
    }
}
