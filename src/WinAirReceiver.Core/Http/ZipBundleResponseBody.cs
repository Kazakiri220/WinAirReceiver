// SPDX-License-Identifier: GPL-3.0-or-later

using System.Buffers;
using System.IO.Compression;

namespace WinAirReceiver.Http;

internal sealed class ZipBundleResponseBody : IHttpResponseBody
{
    public const int CopyBufferSize = FileSliceResponseBody.CopyBufferSize;

    private readonly IFileExchangeProvider provider;
    private readonly string token;
    private readonly IReadOnlyList<SharedFileSnapshot> files;
    private readonly TimeSpan progressTimeout;
    private SharedFileReadLease? firstLease;
    private int writeStarted;
    private int disposed;

    public ZipBundleResponseBody(
        IFileExchangeProvider provider,
        string token,
        IReadOnlyList<SharedFileSnapshot> files,
        SharedFileReadLease firstLease,
        TimeSpan? progressTimeout = null)
    {
        ArgumentNullException.ThrowIfNull(provider);
        ArgumentNullException.ThrowIfNull(token);
        ArgumentNullException.ThrowIfNull(files);
        ArgumentNullException.ThrowIfNull(firstLease);
        if (files.Count == 0)
        {
            throw new ArgumentOutOfRangeException(nameof(files), "A zip bundle requires at least one file.");
        }

        var resolvedTimeout = progressTimeout ?? FileSliceResponseBody.ProgressTimeout;
        if (resolvedTimeout <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(progressTimeout), "The progress timeout must be positive.");
        }

        this.provider = provider;
        this.token = token;
        this.files = files;
        this.firstLease = firstLease;
        this.progressTimeout = resolvedTimeout;
    }

    public long? Length => null;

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
        if (Interlocked.Exchange(ref disposed, 1) == 0)
        {
            var lease = Interlocked.Exchange(ref firstLease, null);
            if (lease is not null)
            {
                return lease.DisposeAsync();
            }
        }

        return ValueTask.CompletedTask;
    }

    private async ValueTask WriteCoreAsync(Stream destination, CancellationToken cancellationToken)
    {
        byte[]? buffer = null;
        try
        {
            buffer = ArrayPool<byte>.Shared.Rent(CopyBufferSize);
            var usedEntryNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            using (var archive = new ZipArchive(destination, ZipArchiveMode.Create, leaveOpen: true))
            {
                for (var index = 0; index < files.Count; index++)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    var file = files[index];
                    var lease = await AcquireLeaseAsync(index, file, cancellationToken).ConfigureAwait(false);
                    try
                    {
                        if (lease.Length != file.Length || lease.LastWriteTimeUtc != file.LastWriteTimeUtc)
                        {
                            throw new IOException("The shared file changed while creating the zip bundle.");
                        }

                        var baseName = FileNameSanitizer.SanitizeForPresentation(file.DisplayName);
                        if (baseName.Length == 0)
                        {
                            baseName = "download.bin";
                        }

                        var entryName = MakeUniqueEntryName(baseName, usedEntryNames);
                        var entry = archive.CreateEntry(entryName, CompressionLevel.NoCompression);
                        entry.LastWriteTime = ClampDosTimestamp(file.LastWriteTimeUtc);

                        if (lease.Stream.CanSeek)
                        {
                            lease.Stream.Seek(0, SeekOrigin.Begin);
                        }

                        await using var entryStream = await entry.OpenAsync(cancellationToken).ConfigureAwait(false);
                        var remaining = lease.Length;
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
                                throw new EndOfStreamException("The shared file ended before its expected length.");
                            }

                            await WriteWithTimeoutAsync(
                                entryStream,
                                buffer.AsMemory(0, read),
                                cancellationToken,
                                progressTimeout).ConfigureAwait(false);
                            remaining -= read;
                        }

                        await entryStream.FlushAsync(cancellationToken).ConfigureAwait(false);
                    }
                    finally
                    {
                        await lease.DisposeAsync().ConfigureAwait(false);
                    }
                }
            }

            await destination.FlushAsync(cancellationToken).ConfigureAwait(false);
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

    private async ValueTask<SharedFileReadLease> AcquireLeaseAsync(
        int index,
        SharedFileSnapshot file,
        CancellationToken cancellationToken)
    {
        if (index == 0)
        {
            var initial = Interlocked.Exchange(ref firstLease, null);
            if (initial is not null)
            {
                return initial;
            }
        }

        var result = await provider.OpenReadAsync(token, file.FileId, DateTimeOffset.UtcNow, cancellationToken).ConfigureAwait(false);
        if (result.Status != FileExchangeOpenStatus.Success || result.Lease is null)
        {
            throw new IOException($"Could not open shared file for bundle ({result.Status}).");
        }

        return result.Lease;
    }

    private static string MakeUniqueEntryName(string baseName, HashSet<string> usedNames)
    {
        if (usedNames.Add(baseName))
        {
            return baseName;
        }

        var stem = Path.GetFileNameWithoutExtension(baseName);
        var ext = Path.GetExtension(baseName);
        for (var i = 1; ; i++)
        {
            var candidate = $"{stem} ({i}){ext}";
            if (usedNames.Add(candidate))
            {
                return candidate;
            }
        }
    }

    private static DateTimeOffset ClampDosTimestamp(DateTimeOffset timestamp)
    {
        var utc = timestamp.ToUniversalTime();
        if (utc.Year < 1980 || utc.Year > 2099)
        {
            return new DateTimeOffset(1980, 1, 1, 0, 0, 0, TimeSpan.Zero);
        }

        return utc;
    }

    private static async ValueTask<int> ReadWithTimeoutAsync(
        Stream source,
        Memory<byte> buffer,
        CancellationToken cancellationToken,
        TimeSpan timeoutDuration)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(timeoutDuration);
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
        TimeSpan timeoutDuration)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(timeoutDuration);
        try
        {
            await destination.WriteAsync(buffer, timeout.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            throw new TimeoutException("The zip bundle response write made no progress before the deadline.");
        }
    }
}
