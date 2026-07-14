// SPDX-License-Identifier: GPL-3.0-or-later

namespace WinAirReceiver.Http;

public interface IUploadHandler
{
    Task<UploadOutcome> HandleUploadAsync(
        UploadRequest request,
        Stream content,
        CancellationToken cancellationToken);
}

public delegate Task<MultipartFormReadResult> MultipartUploadContentReader(
    Stream destination,
    CancellationToken cancellationToken);

public interface IMultipartUploadHandler
{
    Task<UploadOutcome> HandleMultipartUploadAsync(
        MultipartUploadRequest request,
        MultipartUploadContentReader contentReader,
        CancellationToken cancellationToken);
}

public sealed record UploadRequest(
    string SuggestedFileName,
    string? ContentType,
    long DeclaredLength,
    string? RemoteIp);

public sealed record MultipartUploadRequest(
    string ContentType,
    long DeclaredLength,
    string? RemoteIp);

public enum UploadRejectCode
{
    None,
    BadRequest,
    Conflict,
    Busy,
    InsufficientStorage,
    StorageUnavailable
}

public sealed record UploadOutcome(
    bool Accepted,
    string? StoredAsFileName,
    string? RejectReason,
    long BytesWritten)
{
    public UploadRejectCode RejectCode { get; init; } = UploadRejectCode.None;

    public bool AdditionalFilePartsIgnored { get; init; }

    public static UploadOutcome Stored(string storedAsFileName, long bytesWritten)
    {
        return new UploadOutcome(true, storedAsFileName, null, bytesWritten);
    }

    public static UploadOutcome Rejected(UploadRejectCode code, string rejectReason, long bytesWritten = 0)
    {
        return new UploadOutcome(false, null, rejectReason, bytesWritten) { RejectCode = code };
    }
}
