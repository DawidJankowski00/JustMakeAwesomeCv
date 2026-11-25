using System.Diagnostics;
using System.Globalization;
using Jmac.SharedKernel.Files;
using Microsoft.Extensions.Options;

namespace Jmac.Infrastructure.Files;

/// <summary>Outcome of streaming an upload into <see cref="LocalFileStorage"/>.</summary>
public enum LocalUploadOutcome
{
    Stored,
    TooLarge,
}

/// <summary>
/// Disk-backed <see cref="IFileStorage"/> under <c>&lt;data&gt;/server/files/&lt;key&gt;</c> with HMAC-signed
/// URLs served by the API. Keys are strictly validated to prevent path traversal and reparse-point escapes.
/// </summary>
public sealed class LocalFileStorage : IFileStorage
{
    private const int MaxKeyLength = 512;
    private const int CopyBufferSize = 81_920;
    private const int WriteLockStripes = 64;
    private static readonly TimeSpan ReplaceDeadline = TimeSpan.FromSeconds(2);

    private static readonly StringComparison PathComparison =
        OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;

    private static readonly StringComparer PathComparer =
        OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;

    // Striped locks serialize only the final rename/replace (and the deletion) of the same target path so concurrent
    // writers never fight over renaming the same file aside while unrelated keys proceed in parallel. A reader takes one
    // only when it does not find the file.
    private static readonly SemaphoreSlim[] WriteLocks =
        [.. Enumerable.Range(0, WriteLockStripes).Select(_ => new SemaphoreSlim(1, 1))];

    private readonly string _rootPath;
    private readonly string _rootWithSeparator;
    private readonly LocalStorageSigner _signer;
    private readonly IStorageBaseUrl _baseUrl;

    public LocalFileStorage(
        IOptions<LocalStorageOptions> options,
        LocalStorageSigner signer,
        IStorageBaseUrl baseUrl)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(signer);
        ArgumentNullException.ThrowIfNull(baseUrl);

        _rootPath = options.Value.ResolveRootPath();
        _rootWithSeparator = _rootPath.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
            + Path.DirectorySeparatorChar;
        _signer = signer;
        _baseUrl = baseUrl;
    }

    public string RootPath => _rootPath;

    public Task<SignedUrl> GetUploadUrlAsync(string key, string contentType, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(contentType);
        _ = ValidateAndResolvePath(key);

        var (exp, sig) = _signer.SignUpload(key, contentType);
        var expiresAt = DateTimeOffset.FromUnixTimeSeconds(exp);
        var baseUri = _baseUrl.GetBaseUri();
        var relative = string.Create(
            CultureInfo.InvariantCulture,
            $"api/v1/storage/{key}?exp={exp}&ct={Uri.EscapeDataString(contentType)}&sig={sig}");
        var headers = new Dictionary<string, string>(StringComparer.Ordinal) { ["Content-Type"] = contentType };
        return Task.FromResult(new SignedUrl(new Uri(baseUri, relative), expiresAt, headers));
    }

    public Task<SignedUrl> GetDownloadUrlAsync(string key, string fileName, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(fileName);
        _ = ValidateAndResolvePath(key);

        var (exp, sig) = _signer.SignDownload(key, fileName);
        var expiresAt = DateTimeOffset.FromUnixTimeSeconds(exp);
        var baseUri = _baseUrl.GetBaseUri();
        var relative = string.Create(
            CultureInfo.InvariantCulture,
            $"api/v1/storage/{key}?exp={exp}&fn={Uri.EscapeDataString(fileName)}&sig={sig}");
        return Task.FromResult(new SignedUrl(new Uri(baseUri, relative), expiresAt));
    }

    public Task<StoredObject?> GetAsync(string key, CancellationToken cancellationToken)
    {
        var path = ResolvePath(key);
        return ReadSettledAsync(
            path,
            () =>
            {
                EnsureNoReparsePointsUnderRoot(path);

                // One look at the file: its length is the one of the moment it was seen.
                var info = new FileInfo(path);
                return info.Exists ? new StoredObject(info.Length, null) : null;
            },
            cancellationToken);
    }

    public async Task PutAsync(string key, ReadOnlyMemory<byte> content, string contentType, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(contentType);

        await using var stream = new MemoryStream(content.ToArray(), writable: false);
        var outcome = await WriteStreamAsync(key, stream, FileRules.MaxSizeBytes, cancellationToken);
        if (outcome == LocalUploadOutcome.TooLarge)
        {
            throw new InvalidOperationException($"File exceeds the maximum size of {FileRules.MaxSizeBytes} bytes.");
        }
    }

    public async Task<byte[]> ReadHeaderAsync(string key, int length, CancellationToken cancellationToken)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(length);
        await using var stream = await OpenReadAsync(key, cancellationToken);
        if (stream is null)
        {
            return [];
        }

        var buffer = new byte[length];
        var total = 0;
        while (total < length)
        {
            var read = await stream.ReadAsync(buffer.AsMemory(total, length - total), cancellationToken);
            if (read == 0)
            {
                break;
            }

            total += read;
        }

        return total == length ? buffer : buffer[..total];
    }

    public async Task<byte[]?> ReadAllAsync(string key, CancellationToken cancellationToken)
    {
        await using var stream = await OpenReadAsync(key, cancellationToken);
        if (stream is null)
        {
            return null;
        }

        using var content = new MemoryStream();
        await stream.CopyToAsync(content, cancellationToken);
        return content.ToArray();
    }

    public async Task DeleteAsync(string key, CancellationToken cancellationToken)
    {
        var path = ResolvePath(key);
        var gate = GateFor(path);
        await gate.WaitAsync(cancellationToken);
        try
        {
            EnsureNoReparsePointsUnderRoot(path);
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
        finally
        {
            gate.Release();
        }
    }

    /// <summary>
    /// Streams <paramref name="source"/> into a temporary file next to the target, enforcing
    /// <paramref name="maxBytes"/> while reading, and atomically renames it on completion.
    /// Deletes the temporary file on size limit, cancellation or any error.
    /// </summary>
    public async Task<LocalUploadOutcome> WriteStreamAsync(string key, Stream source, long maxBytes, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(source);
        var targetPath = ValidateAndResolvePath(key);
        var parentDir = Path.GetDirectoryName(targetPath)!;

        Directory.CreateDirectory(_rootPath);
        EnsureNoReparsePointsUnderRoot(parentDir);
        Directory.CreateDirectory(parentDir);
        EnsureNoReparsePointsUnderRoot(parentDir);

        var tempPath = Path.Combine(parentDir, $".{Path.GetFileName(targetPath)}.{Guid.NewGuid():N}.tmp");
        var moved = false;
        try
        {
            var buffer = new byte[CopyBufferSize];
            long totalRead = 0;

            await using (var tempStream = new FileStream(
                tempPath, FileMode.CreateNew, FileAccess.Write, FileShare.None, CopyBufferSize, useAsync: true))
            {
                while (true)
                {
                    var read = await source.ReadAsync(buffer, cancellationToken);
                    if (read == 0)
                    {
                        break;
                    }

                    totalRead += read;
                    if (totalRead > maxBytes)
                    {
                        return LocalUploadOutcome.TooLarge;
                    }

                    await tempStream.WriteAsync(buffer.AsMemory(0, read), cancellationToken);
                }

                await tempStream.FlushAsync(cancellationToken);
            }

            if (File.Exists(targetPath))
            {
                EnsureNotReparsePoint(targetPath);
            }

            await ReplaceTargetAsync(tempPath, targetPath, parentDir, cancellationToken);
            moved = true;
            return LocalUploadOutcome.Stored;
        }
        finally
        {
            if (!moved && File.Exists(tempPath))
            {
                try
                {
                    File.Delete(tempPath);
                }
                catch (IOException)
                {
                    // Best-effort cleanup of temp file.
                }
            }
        }
    }

    /// <summary>Opens an existing stored file for streaming download, or returns null when absent.</summary>
    public Task<FileStream?> OpenReadAsync(string key, CancellationToken cancellationToken)
    {
        var path = ResolvePath(key);
        return ReadSettledAsync(
            path,
            () =>
            {
                EnsureNoReparsePointsUnderRoot(path);
                return File.Exists(path)
                    ? new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete, CopyBufferSize, useAsync: true)
                    : null;
            },
            cancellationToken);
    }

    /// <summary>
    /// Reads at once when the file is there. A file that is absent or cannot be read may be in the middle of being replaced
    /// (<see cref="TryReplaceByRenamingAside"/>): that is waited for and the file read again, and what is found then counts.
    /// </summary>
    internal static async Task<T?> ReadSettledAsync<T>(string path, Func<T?> read, CancellationToken cancellationToken)
        where T : class
    {
        ArgumentNullException.ThrowIfNull(read);
        try
        {
            if (read() is { } found)
            {
                return found;
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // Moved aside or deleted between two looks at it.
        }

        var gate = GateFor(path);
        await gate.WaitAsync(cancellationToken);
        try
        {
            return read();
        }
        catch (Exception exception) when (exception is FileNotFoundException or DirectoryNotFoundException)
        {
            return null;
        }
        finally
        {
            gate.Release();
        }
    }

    internal static SemaphoreSlim GateFor(string path) => WriteLocks[(PathComparer.GetHashCode(path) & int.MaxValue) % WriteLocks.Length];

    /// <summary>
    /// Moves <paramref name="tempPath"/> into <paramref name="targetPath"/>. On Windows, replacing a target file
    /// that another request is currently reading (even when opened with <see cref="FileShare.Delete"/>) can throw
    /// <see cref="UnauthorizedAccessException"/> or <see cref="IOException"/>; renaming the existing target aside
    /// first lets the open reader finish on the old handle while new readers immediately see the replacement.
    /// Serialized per target-path stripe and retried until <see cref="ReplaceDeadline"/> for transient external locks.
    /// </summary>
    private static async Task ReplaceTargetAsync(string tempPath, string targetPath, string parentDir, CancellationToken cancellationToken)
    {
        var gate = GateFor(targetPath);
        await gate.WaitAsync(cancellationToken);
        try
        {
            var start = Stopwatch.GetTimestamp();
            var delayMs = 10;
            while (true)
            {
                try
                {
                    File.Move(tempPath, targetPath, overwrite: true);
                    return;
                }
                catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
                {
                    if (TryReplaceByRenamingAside(tempPath, targetPath, parentDir))
                    {
                        return;
                    }

                    if (Stopwatch.GetElapsedTime(start) >= ReplaceDeadline)
                    {
                        throw;
                    }

                    await Task.Delay(delayMs, cancellationToken);
                    delayMs = Math.Min(delayMs * 2, 100);
                }
            }
        }
        finally
        {
            gate.Release();
        }
    }

    // Between moving targetPath aside and moving tempPath into place the file is absent: readers that do not find it wait
    // for the lock held here and look again (ReadSettledAsync).
    private static bool TryReplaceByRenamingAside(string tempPath, string targetPath, string parentDir)
    {
        var retiredPath = Path.Combine(parentDir, $".{Path.GetFileName(targetPath)}.{Guid.NewGuid():N}.old");
        var retired = false;
        var replaced = false;
        try
        {
            if (File.Exists(targetPath))
            {
                File.Move(targetPath, retiredPath, overwrite: false);
                retired = true;
            }

            File.Move(tempPath, targetPath, overwrite: true);
            replaced = true;
            return true;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            if (retired && !File.Exists(targetPath))
            {
                try
                {
                    File.Move(retiredPath, targetPath, overwrite: false);
                    retired = false;
                }
                catch (Exception restoreException) when (restoreException is IOException or UnauthorizedAccessException)
                {
                    // Another writer already placed a file at targetPath.
                }
            }

            return false;
        }
        finally
        {
            if (retired && replaced && File.Exists(retiredPath))
            {
                try
                {
                    File.Delete(retiredPath);
                }
                catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
                {
                    // Best-effort cleanup; on Windows a reader holding FileShare.Delete unlinks it on close.
                }
            }
        }
    }

    /// <summary>Validates <paramref name="key"/> and resolves its full path under <see cref="RootPath"/>.</summary>
    /// <exception cref="ArgumentException">The key is malformed, escapes the root or traverses a reparse point.</exception>
    public string ValidateAndResolvePath(string key)
    {
        var fullPath = ResolvePath(key);
        EnsureNoReparsePointsUnderRoot(fullPath);
        return fullPath;
    }

    private string ResolvePath(string key)
    {
        if (!TryValidateKey(key, out var segments))
        {
            throw new ArgumentException("Invalid storage key.", nameof(key));
        }

        var combined = Path.Combine([_rootPath, .. segments]);
        var fullPath = Path.GetFullPath(combined);
        if (!fullPath.StartsWith(_rootWithSeparator, PathComparison))
        {
            throw new ArgumentException("Storage key escapes the storage root.", nameof(key));
        }

        return fullPath;
    }

    /// <summary>Checks that <paramref name="key"/> is a safe relative forward-slash key.</summary>
    public static bool TryValidateKey(string? key, out string[] segments)
    {
        segments = [];
        if (string.IsNullOrWhiteSpace(key) || key.Length > MaxKeyLength)
        {
            return false;
        }

        if (key.StartsWith('/') || key.EndsWith('/')
            || key.Contains('\\', StringComparison.Ordinal)
            || key.Contains(':', StringComparison.Ordinal)
            || key.Contains('%', StringComparison.Ordinal)
            || Path.IsPathRooted(key))
        {
            return false;
        }

        if (key.Any(char.IsControl))
        {
            return false;
        }

        var parts = key.Split('/');
        if (parts.Any(part =>
            string.IsNullOrEmpty(part)
            || part is "." or ".."
            || part.EndsWith(' ')
            || part.EndsWith('.')
            || part.AsSpan().IndexOfAny(FileRules.InvalidNameCharacters) >= 0))
        {
            return false;
        }

        segments = parts;
        return true;
    }

    private void EnsureNoReparsePointsUnderRoot(string targetPath)
    {
        if (Directory.Exists(_rootPath))
        {
            EnsureNotReparsePoint(_rootPath);
        }

        var relative = Path.GetRelativePath(_rootPath, targetPath);
        if (relative is "." or "")
        {
            return;
        }

        var current = _rootPath;
        foreach (var part in relative.Split([Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar], StringSplitOptions.RemoveEmptyEntries))
        {
            current = Path.Combine(current, part);
            if (Directory.Exists(current) || File.Exists(current))
            {
                EnsureNotReparsePoint(current);
            }
        }
    }

    private static void EnsureNotReparsePoint(string path)
    {
        FileAttributes attributes;
        try
        {
            attributes = File.GetAttributes(path);
        }
        catch (Exception exception) when (exception is FileNotFoundException or DirectoryNotFoundException)
        {
            // Concurrently moved aside or deleted between File.Exists and File.GetAttributes.
            return;
        }

        if (attributes.HasFlag(FileAttributes.ReparsePoint))
        {
            throw new ArgumentException("Storage path cannot traverse a symbolic link or junction.", nameof(path));
        }
    }
}
