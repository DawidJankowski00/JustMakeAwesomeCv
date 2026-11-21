namespace Jmac.PdfRenderer.IntegrationTests;

/// <summary>A request body of unknown length that never ends; reading past <c>failAfterBytes</c> fails.</summary>
internal sealed class EndlessBody(long failAfterBytes) : Stream
{
    private long _read;

    public override bool CanRead => true;

    public override bool CanSeek => false;

    public override bool CanWrite => false;

    public override long Length => throw new NotSupportedException();

    public override long Position
    {
        get => _read;
        set => throw new NotSupportedException();
    }

    public override int Read(byte[] buffer, int offset, int count)
    {
        if (_read > failAfterBytes)
        {
            throw new IOException($"Read {_read} bytes: the server should have stopped at its limit.");
        }

        buffer.AsSpan(offset, count).Fill((byte)' ');
        _read += count;
        return count;
    }

    public override void Flush()
    {
    }

    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

    public override void SetLength(long value) => throw new NotSupportedException();

    public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
}
