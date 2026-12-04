// SPDX-License-Identifier: GPL-3.0-or-later

using WinAirReceiver.Diagnostics;
using WinAirReceiver.Http;

namespace WinAirReceiver.Windows.FileReceive;

internal sealed record ReceivedFileInfo(string DisplayName, long Length, DateTimeOffset ReceivedAt);

internal sealed class ReceiveFolderUploadHandler : IUploadHandler, IMultipartUploadHandler
{
    public const long DefaultFreeSpaceMarginBytes = 1024L * 1024 * 1024;
    public const int DefaultMaxConcurrentUploads = 3;
    public const int MaxConcurrentUploadsCeiling = 16;

    private readonly object gate = new();
    private readonly string receiveRoot;
    private readonly IStructuredLogger logger;
    private readonly int maxConcurrentUploads;
    private readonly long freeSpaceMarginBytes;
    private readonly Func<string, long> availableFreeBytesProvider;
    private readonly Action<ReceivedFileInfo>? onFileReceived;
    private long reservedBytes;
    private int activeUploads;

    public ReceiveFolderUploadHandler(
        string receiveRoot,
        IStructuredLogger logger,
        int maxConcurrentUploads = DefaultMaxConcurrentUploads,
        long freeSpaceMarginBytes = DefaultFreeSpaceMarginBytes,
        Func<string, long>? availableFreeBytesProvider = null,
        Action<ReceivedFileInfo>? onFileReceived = null)
    {
        if (maxConcurrentUploads <= 0 || maxConcurrentUploads > MaxConcurrentUploadsCeiling)
        {
            throw new ArgumentOutOfRangeException(nameof(maxConcurrentUploads), "Upload concurrency must be between 1 and 16.");
        }

        this.receiveRoot = ValidateReceiveRoot(receiveRoot);
        this.logger = logger;
        this.maxConcurrentUploads = maxConcurrentUploads;
        this.freeSpaceMarginBytes = freeSpaceMarginBytes;
        this.availableFreeBytesProvider = availableFreeBytesProvider ?? GetAvailableFreeBytes;
        this.onFileReceived = onFileReceived;

        Directory.CreateDirectory(this.receiveRoot);
        PrepareIncomingDirectory(this.receiveRoot);
        DeleteIncompleteParts(this.receiveRoot);
    }

    public string ReceiveRoot => receiveRoot;

    public async Task<UploadOutcome> HandleUploadAsync(
        UploadRequest request,
        Stream content,
        CancellationToken cancellationToken)
    {
        if (request.DeclaredLength < 0)
        {
            return UploadOutcome.Rejected(UploadRejectCode.BadRequest, "Content-Length is required.");
        }

        if (!TryReserve(request.DeclaredLength, out var reserveFailure))
        {
            return reserveFailure;
        }

        var tempPath = Path.Combine(GetIncomingDirectory(receiveRoot), $"{Guid.NewGuid():N}.part");
        try
        {
            var bytesWritten = await WriteTempFileAsync(tempPath, content, request.DeclaredLength, cancellationToken)
                .ConfigureAwait(false);
            var destinationPath = CreateAvailableDestinationPath(request.SuggestedFileName);
            File.Move(tempPath, destinationPath);
            var storedAs = Path.GetFileName(destinationPath);
            logger.Log("information", LogStages.FileReceive, "upload_stored", new Dictionary<string, object?>
            {
                ["bytes"] = bytesWritten,
                ["storedFileNameLength"] = storedAs.Length,
                ["declaredLength"] = request.DeclaredLength
            }, remoteIp: request.RemoteIp);
            NotifyFileReceived(storedAs, bytesWritten);
            return UploadOutcome.Stored(storedAs, bytesWritten);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException or ArgumentException)
        {
            logger.Log("warning", LogStages.FileReceive, "upload_store_failed", new Dictionary<string, object?>
            {
                ["exceptionType"] = ex.GetType().FullName,
                ["declaredLength"] = request.DeclaredLength
            }, remoteIp: request.RemoteIp);
            return UploadOutcome.Rejected(UploadRejectCode.StorageUnavailable, "The receiver could not store the uploaded file.");
        }
        finally
        {
            Release(request.DeclaredLength);
            TryDeleteTempFile(tempPath);
        }
    }

    public async Task<UploadOutcome> HandleMultipartUploadAsync(
        MultipartUploadRequest request,
        MultipartUploadContentReader contentReader,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(contentReader);
        if (request.DeclaredLength < 0)
        {
            return UploadOutcome.Rejected(UploadRejectCode.BadRequest, "Content-Length is required.");
        }

        if (!TryReserve(request.DeclaredLength, out var reserveFailure))
        {
            return reserveFailure;
        }

        var tempPath = Path.Combine(GetIncomingDirectory(receiveRoot), $"{Guid.NewGuid():N}.part");
        try
        {
            MultipartFormReadResult parsed;
            await using (var output = new FileStream(
                tempPath,
                FileMode.CreateNew,
                FileAccess.Write,
                FileShare.None,
                64 * 1024,
                FileOptions.Asynchronous | FileOptions.SequentialScan))
            {
                parsed = await contentReader(output, cancellationToken).ConfigureAwait(false);
                await output.FlushAsync(cancellationToken).ConfigureAwait(false);
                output.Flush(flushToDisk: true);
            }

            var destinationPath = CreateAvailableDestinationPath(parsed.File.SuggestedFileName);
            File.Move(tempPath, destinationPath);
            var storedAs = Path.GetFileName(destinationPath);
            logger.Log("information", LogStages.FileReceive, "multipart_upload_stored", new Dictionary<string, object?>
            {
                ["bytes"] = parsed.File.BytesWritten,
                ["storedFileNameLength"] = storedAs.Length,
                ["declaredLength"] = request.DeclaredLength,
                ["additionalFilePartIgnored"] = parsed.AdditionalFilePartEncountered
            }, remoteIp: request.RemoteIp);
            NotifyFileReceived(storedAs, parsed.File.BytesWritten);
            return UploadOutcome.Stored(storedAs, parsed.File.BytesWritten) with
            {
                AdditionalFilePartsIgnored = parsed.AdditionalFilePartEncountered
            };
        }
        catch (MultipartFormParseException)
        {
            return UploadOutcome.Rejected(UploadRejectCode.BadRequest, "Malformed multipart upload.");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException or ArgumentException)
        {
            logger.Log("warning", LogStages.FileReceive, "multipart_upload_store_failed", new Dictionary<string, object?>
            {
                ["exceptionType"] = ex.GetType().FullName,
                ["declaredLength"] = request.DeclaredLength
            }, remoteIp: request.RemoteIp);
            return UploadOutcome.Rejected(UploadRejectCode.StorageUnavailable, "The receiver could not store the uploaded file.");
        }
        finally
        {
            Release(request.DeclaredLength);
            TryDeleteTempFile(tempPath);
        }
    }

    private void NotifyFileReceived(string displayName, long length)
    {
        try
        {
            onFileReceived?.Invoke(new ReceivedFileInfo(displayName, length, DateTimeOffset.UtcNow));
        }
        catch (Exception ex)
        {
            // A UI notification must not turn an already stored upload into a reported failure.
            logger.Log("warning", LogStages.FileReceive, "upload_notification_failed", new Dictionary<string, object?>
            {
                ["exceptionType"] = ex.GetType().FullName
            });
        }
    }

    public static string? GetCloudSyncWarning(string receiveRoot)
    {
        var fullRoot = Path.GetFullPath(receiveRoot).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        foreach (var variable in new[] { "OneDrive", "OneDriveConsumer", "OneDriveCommercial" })
        {
            var value = Environment.GetEnvironmentVariable(variable);
            if (string.IsNullOrWhiteSpace(value))
            {
                continue;
            }

            var fullCloudRoot = Path.GetFullPath(value).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            if (fullRoot.Equals(fullCloudRoot, StringComparison.OrdinalIgnoreCase)
                || fullRoot.StartsWith(fullCloudRoot + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
            {
                return "Received files will sync to OneDrive because the receive folder is under a OneDrive folder.";
            }
        }

        return null;
    }

    public static string ValidateReceiveRoot(string receiveRoot)
    {
        if (string.IsNullOrWhiteSpace(receiveRoot))
        {
            throw new ArgumentException("Receive folder is empty.", nameof(receiveRoot));
        }

        var fullPath = Path.GetFullPath(receiveRoot);
        if (IsUncPath(fullPath) || IsNetworkDrive(fullPath))
        {
            throw new InvalidOperationException("Receive folder must be a local folder for this release.");
        }

        if (IsBareDriveRoot(fullPath))
        {
            throw new InvalidOperationException("Receive folder cannot be a drive root.");
        }

        if (IsUnderSystemDirectory(fullPath))
        {
            throw new InvalidOperationException("Receive folder cannot be under a Windows or Program Files system directory.");
        }

        Directory.CreateDirectory(fullPath);
        var probePath = Path.Combine(fullPath, $".winaireceiver-write-probe-{Guid.NewGuid():N}.tmp");
        try
        {
            File.WriteAllBytes(probePath, []);
        }
        finally
        {
            TryDeleteTempFile(probePath);
        }

        return fullPath;
    }

    private bool TryReserve(long declaredLength, out UploadOutcome failure)
    {
        lock (gate)
        {
            if (activeUploads >= maxConcurrentUploads)
            {
                failure = UploadOutcome.Rejected(UploadRejectCode.Busy, "The receiver is busy with other uploads. Try again in a moment.");
                return false;
            }

            var availableBytes = availableFreeBytesProvider(receiveRoot);
            var usableBytes = Math.Max(0, availableBytes - freeSpaceMarginBytes);
            if (reservedBytes + declaredLength > usableBytes)
            {
                failure = UploadOutcome.Rejected(UploadRejectCode.InsufficientStorage, "Not enough free space on the receiving PC.");
                return false;
            }

            activeUploads++;
            reservedBytes += declaredLength;
            failure = UploadOutcome.Rejected(UploadRejectCode.BadRequest, string.Empty);
            return true;
        }
    }

    private void Release(long declaredLength)
    {
        lock (gate)
        {
            activeUploads = Math.Max(0, activeUploads - 1);
            reservedBytes = Math.Max(0, reservedBytes - declaredLength);
        }
    }

    private async Task<long> WriteTempFileAsync(
        string tempPath,
        Stream content,
        long declaredLength,
        CancellationToken cancellationToken)
    {
        long total = 0;
        var buffer = new byte[64 * 1024];
        await using var output = new FileStream(
            tempPath,
            FileMode.CreateNew,
            FileAccess.Write,
            FileShare.None,
            buffer.Length,
            FileOptions.Asynchronous | FileOptions.SequentialScan);
        while (total < declaredLength)
        {
            var read = await content.ReadAsync(buffer.AsMemory(0, (int)Math.Min(buffer.Length, declaredLength - total)), cancellationToken)
                .ConfigureAwait(false);
            if (read == 0)
            {
                throw new EndOfStreamException("Upload ended before Content-Length bytes were received.");
            }

            await output.WriteAsync(buffer.AsMemory(0, read), cancellationToken).ConfigureAwait(false);
            total += read;
        }

        await output.FlushAsync(cancellationToken).ConfigureAwait(false);
        output.Flush(flushToDisk: true);
        return total;
    }

    private string CreateAvailableDestinationPath(string sanitizedFileName)
    {
        var safeName = Path.GetFileName(sanitizedFileName);
        if (string.IsNullOrWhiteSpace(safeName))
        {
            throw new InvalidOperationException("Sanitized filename was empty.");
        }

        var extension = Path.GetExtension(safeName);
        var stem = Path.GetFileNameWithoutExtension(safeName);
        for (var i = 0; i < 1000; i++)
        {
            var candidateName = i == 0
                ? safeName
                : string.Create(System.Globalization.CultureInfo.InvariantCulture, $"{stem} ({i}){extension}");
            var candidate = Path.GetFullPath(Path.Combine(receiveRoot, candidateName));
            AssertUnderReceiveRoot(candidate);
            if (!File.Exists(candidate))
            {
                return candidate;
            }
        }

        throw new InvalidOperationException("Could not choose a collision-free filename.");
    }

    private void AssertUnderReceiveRoot(string candidate)
    {
        var root = receiveRoot.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        if (!candidate.StartsWith(root + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException("Upload destination escaped the receive folder.");
        }
    }

    private static void PrepareIncomingDirectory(string root)
    {
        var incoming = GetIncomingDirectory(root);
        Directory.CreateDirectory(incoming);
        try
        {
            var info = new DirectoryInfo(incoming);
            info.Attributes |= FileAttributes.Hidden;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }
    }

    private static void DeleteIncompleteParts(string root)
    {
        var incoming = GetIncomingDirectory(root);
        foreach (var part in Directory.EnumerateFiles(incoming, "*.part", SearchOption.TopDirectoryOnly))
        {
            TryDeleteTempFile(part);
        }
    }

    private static string GetIncomingDirectory(string root) => Path.Combine(root, ".incoming");

    private static bool IsUncPath(string fullPath)
    {
        return fullPath.StartsWith(@"\\", StringComparison.Ordinal);
    }

    private static bool IsNetworkDrive(string fullPath)
    {
        var root = Path.GetPathRoot(fullPath);
        if (string.IsNullOrWhiteSpace(root))
        {
            return false;
        }

        try
        {
            return new DriveInfo(root).DriveType == DriveType.Network;
        }
        catch (Exception ex) when (ex is ArgumentException or IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    private static bool IsBareDriveRoot(string fullPath)
    {
        var root = Path.GetPathRoot(fullPath);
        return !string.IsNullOrWhiteSpace(root)
            && fullPath.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
                .Equals(root.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar), StringComparison.OrdinalIgnoreCase);
    }

    private static bool IsUnderSystemDirectory(string fullPath)
    {
        foreach (var directory in new[]
        {
            Environment.GetFolderPath(Environment.SpecialFolder.Windows),
            Environment.GetFolderPath(Environment.SpecialFolder.System),
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86)
        })
        {
            if (string.IsNullOrWhiteSpace(directory))
            {
                continue;
            }

            var systemPath = Path.GetFullPath(directory).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            var path = fullPath.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            if (path.Equals(systemPath, StringComparison.OrdinalIgnoreCase)
                || path.StartsWith(systemPath + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    private static long GetAvailableFreeBytes(string root)
    {
        var driveRoot = Path.GetPathRoot(Path.GetFullPath(root));
        if (string.IsNullOrWhiteSpace(driveRoot))
        {
            throw new InvalidOperationException("Receive folder drive could not be resolved.");
        }

        return new DriveInfo(driveRoot).AvailableFreeSpace;
    }

    private static void TryDeleteTempFile(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
        }
    }
}
