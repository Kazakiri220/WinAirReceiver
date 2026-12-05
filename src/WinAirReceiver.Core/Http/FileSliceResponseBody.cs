// SPDX-License-Identifier: GPL-3.0-or-later

using System.Buffers;

namespace WinAirReceiver.Http;

internal sealed class FileSliceResponseBody : IHttpResponseBody
{
    public const int CopyBufferSize = 128 * 1024;
    public static readonly TimeSpan ProgressTimeout = TimeSpan.FromSeconds(30);

    private readonly SharedFileReadLease lease;
    private readonly long start;
    private readonly long length;
    private readonly TimeSpan progressTimeout;
    private int disposed;
    private int writeStarted;

    public FileSliceResponseBody(
        SharedFileReadLease lease,
        long start,
        long length,
        TimeSpan? progressTimeout = null)
    {
        ArgumentNullException.ThrowIfNull(lease);
        if (start < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(start));
        }

        if (length < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(length));
        }

        if (checked(start + length) > lease.Length)
        {
            throw new ArgumentOutOfRangeException(nameof(length), "The response slice exceeds the registered file length.");
        }

        var resolvedProgressTimeout = progressTimeout ?? ProgressTimeout;
        if (resolvedProgressTimeout <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(progressTimeout), "The progress timeout must be positive.");
        }

        this.lease = lease;
        this.start = start;
        this.length = length;
        this.progressTimeout = resolvedProgressTimeout;
    }

    public long? Length => length;

    public ValueTask WriteToAsync(Stream destination, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(destination);
        if (Interlocked.Exchange(ref writeStarted, 1) != 0)
        {
            throw new InvalidOperationException("A streaming response body can only be written once.");
        }

        return WriteCoreAsync(destination, cancellationToken);
    }

    public ValueTask DisposeAsync()
    {
        return Interlocked.Exchange(ref disposed, 1) == 0
            ? lease.DisposeAsync()
            : ValueTask.CompletedTask;
    }

    private async ValueTask WriteCoreAsync(Stream destination, CancellationToken cancellationToken)
    {
        byte[]? buffer = null;
        try
        {
            // A non-seekable provider stream is required to already be positioned at the slice start.
            if (lease.Stream.CanSeek)
            {
                lease.Stream.Seek(start, SeekOrigin.Begin);
            }

            buffer = ArrayPool<byte>.Shared.Rent(CopyBufferSize);
            var remaining = length;
            while (remaining > 0)
            {
                var requested = (int)Math.Min(CopyBufferSize, remaining);
                var read = await ReadWithTimeoutAsync(
                    lease.Stream,
                    buffer.AsMemory(0, requested),
                    cancellationToken,
                    progressTimeout).ConfigureAwait(false);
                if (read == 0)
                {
                    throw new EndOfStreamException("The shared file ended before the requested response slice.");
                }

                await WriteWithTimeoutAsync(
                    destination,
                    buffer.AsMemory(0, read),
                    cancellationToken,
                    progressTimeout).ConfigureAwait(false);
                remaining = checked(remaining - read);
            }
        }
        finally
        {
            if (buffer is not null)
            {
                ArrayPool<byte>.Shared.Return(buffer);
            }

            await DisposeAsync().ConfigureAwait(false);
        }
    }

    private static async ValueTask<int> ReadWithTimeoutAsync(
        Stream source,
        Memory<byte> buffer,
        CancellationToken cancellationToken,
        TimeSpan progressTimeout)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(progressTimeout);
        try
        {
            return await source.ReadAsync(buffer, timeout.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            throw new TimeoutException("The shared file read made no progress before the deadline.");
        }
    }

    private static async ValueTask WriteWithTimeoutAsync(
        Stream destination,
        ReadOnlyMemory<byte> buffer,
        CancellationToken cancellationToken,
        TimeSpan progressTimeout)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(progressTimeout);
        try
        {
            await destination.WriteAsync(buffer, timeout.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            throw new TimeoutException("The HTTP response write made no progress before the deadline.");
        }
    }
}
