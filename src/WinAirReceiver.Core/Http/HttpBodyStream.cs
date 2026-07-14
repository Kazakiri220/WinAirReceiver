// SPDX-License-Identifier: GPL-3.0-or-later

namespace WinAirReceiver.Http;

internal sealed class HttpBodyStream : Stream
{
    private readonly Stream inner;
    private readonly byte[] prefix;
    private int prefixOffset;
    private long remaining;

    public HttpBodyStream(Stream inner, byte[] prefix, long length)
    {
        this.inner = inner;
        this.prefix = prefix.Length <= length ? prefix : prefix.AsSpan(0, checked((int)length)).ToArray();
        remaining = length;
    }

    public long BytesRead { get; private set; }

    public override bool CanRead => true;

    public override bool CanSeek => false;

    public override bool CanWrite => false;

    public override long Length => throw new NotSupportedException();

    public override long Position
    {
        get => BytesRead;
        set => throw new NotSupportedException();
    }

    public override void Flush()
    {
    }

    public override int Read(byte[] buffer, int offset, int count)
    {
        return ReadAsync(buffer.AsMemory(offset, count)).AsTask().GetAwaiter().GetResult();
    }

    public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
    {
        if (remaining == 0 || buffer.Length == 0)
        {
            return 0;
        }

        var readLimit = (int)Math.Min(buffer.Length, remaining);
        if (prefixOffset < prefix.Length)
        {
            var prefixCount = Math.Min(readLimit, prefix.Length - prefixOffset);
            prefix.AsSpan(prefixOffset, prefixCount).CopyTo(buffer.Span);
            prefixOffset += prefixCount;
            remaining -= prefixCount;
            BytesRead += prefixCount;
            return prefixCount;
        }

        var read = await inner.ReadAsync(buffer[..readLimit], cancellationToken).ConfigureAwait(false);
        if (read == 0 && remaining > 0)
        {
            throw new EndOfStreamException("HTTP request body ended before Content-Length bytes were received.");
        }

        remaining -= read;
        BytesRead += read;
        return read;
    }

    public override long Seek(long offset, SeekOrigin origin)
    {
        throw new NotSupportedException();
    }

    public override void SetLength(long value)
    {
        throw new NotSupportedException();
    }

    public override void Write(byte[] buffer, int offset, int count)
    {
        throw new NotSupportedException();
    }
}
