using System.Text;

namespace Jmac.PdfRenderer;

/// <summary>Reads the CV document from a request body, never holding more than the size limit.</summary>
internal static class RequestDocument
{
    private const int ChunkBytes = 16 * 1024;

    /// <summary>The body as UTF-8 text, or null as soon as it grows past <paramref name="maxBytes"/>.</summary>
    public static async Task<string?> ReadAsync(Stream body, int maxBytes, CancellationToken cancellationToken)
    {
        using var buffer = new MemoryStream();
        var chunk = new byte[ChunkBytes];
        int read;
        while ((read = await body.ReadAsync(chunk, cancellationToken)) > 0)
        {
            if (buffer.Length + read > maxBytes)
            {
                return null;
            }

            await buffer.WriteAsync(chunk.AsMemory(0, read), cancellationToken);
        }

        return Encoding.UTF8.GetString(buffer.GetBuffer(), 0, (int)buffer.Length);
    }
}
