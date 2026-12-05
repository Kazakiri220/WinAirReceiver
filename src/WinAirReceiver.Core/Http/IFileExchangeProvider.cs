// SPDX-License-Identifier: GPL-3.0-or-later

using System.Runtime.ExceptionServices;

namespace WinAirReceiver.Http;

/// <summary>
/// Host-neutral access to the one ephemeral file-exchange session.
/// Implementations must treat <paramref name="token"/> and <paramref name="fileId"/> as opaque
/// credentials and must never expose a local filesystem path through this contract.
/// </summary>
public interface IFileExchangeProvider
{
    FileExchangeSnapshot? TryGetSnapshot(string token, DateTimeOffset now);

    ValueTask<FileExchangeOpenResult> OpenReadAsync(
        string token,
        string fileId,
        DateTimeOffset now,
        CancellationToken cancellationToken);

    JoinCodeRedemptionResult RedeemJoinCode(
        string code,
        string? remoteIp,
        DateTimeOffset now);

    FileExchangeMessageResult SubmitMessage(
        string token,
        string text,
        DateTimeOffset now) => FileExchangeMessageResult.Failure(FileExchangeMessageStatus.Unavailable);

    string? TryGetActiveDirectToken(DateTimeOffset now) => null;
}

public enum SharedMessageSender
{
    Pc,
    Remote
}

public sealed record SharedMessageSnapshot(
    string MessageId,
    SharedMessageSender Sender,
    string Text,
    DateTimeOffset CreatedAtUtc);

public enum FileExchangeMessageStatus
{
    Success,
    NotFound,
    Forbidden,
    InvalidText,
    TooManyMessages,
    Unavailable
}

public sealed record FileExchangeMessageResult(
    FileExchangeMessageStatus Status,
    SharedMessageSnapshot? Message)
{
    public static FileExchangeMessageResult Success(SharedMessageSnapshot message)
    {
        ArgumentNullException.ThrowIfNull(message);
        return new FileExchangeMessageResult(FileExchangeMessageStatus.Success, message);
    }

    public static FileExchangeMessageResult Failure(FileExchangeMessageStatus status)
    {
        if (status == FileExchangeMessageStatus.Success)
        {
            throw new ArgumentOutOfRangeException(nameof(status));
        }

        return new FileExchangeMessageResult(status, Message: null);
    }

    public override string ToString() => Status.ToString();
}

public sealed record FileExchangeSnapshot(
    string SessionId,
    DateTimeOffset ExpiresAt,
    bool AllowUploads,
    IReadOnlyList<SharedFileSnapshot> Files,
    IReadOnlyList<SharedMessageSnapshot> Messages)
{
    public FileExchangeSnapshot(
        string sessionId,
        DateTimeOffset expiresAt,
        bool allowUploads,
        IReadOnlyList<SharedFileSnapshot> files)
        : this(sessionId, expiresAt, allowUploads, files, Array.Empty<SharedMessageSnapshot>())
    {
    }
}

public sealed record SharedFileSnapshot(
    string FileId,
    string DisplayName,
    long Length,
    DateTimeOffset LastWriteTimeUtc);

public enum FileExchangeOpenStatus
{
    Success,
    NotFound,
    Expired,
    Changed,
    TooManyDownloads,
    Unavailable
}

public sealed class FileExchangeOpenResult
{
    private FileExchangeOpenResult(FileExchangeOpenStatus status, SharedFileReadLease? lease)
    {
        Status = status;
        Lease = lease;
    }

    public FileExchangeOpenStatus Status { get; }

    public SharedFileReadLease? Lease { get; }

    public static FileExchangeOpenResult Success(SharedFileReadLease lease)
    {
        ArgumentNullException.ThrowIfNull(lease);
        return new FileExchangeOpenResult(FileExchangeOpenStatus.Success, lease);
    }

    public static FileExchangeOpenResult Failure(FileExchangeOpenStatus status)
    {
        if (status == FileExchangeOpenStatus.Success)
        {
            throw new ArgumentOutOfRangeException(nameof(status), "A successful open result requires a read lease.");
        }

        return new FileExchangeOpenResult(status, lease: null);
    }

    public override string ToString() => Status.ToString();
}

public enum JoinCodeRedemptionStatus
{
    Success,
    Rejected,
    RateLimited
}

/// <summary>
/// Result of redeeming a manual join code. The success token is deliberately omitted from
/// <see cref="ToString"/> so routine structured logging cannot disclose the bearer credential.
/// </summary>
public sealed class JoinCodeRedemptionResult
{
    private JoinCodeRedemptionResult(JoinCodeRedemptionStatus status, string? token)
    {
        Status = status;
        Token = token;
    }

    public JoinCodeRedemptionStatus Status { get; }

    public string? Token { get; }

    public static JoinCodeRedemptionResult Success(string token)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(token);
        if (!FileExchangeSecrets.IsValidDirectToken(token))
        {
            throw new ArgumentException("The success token is not a valid direct session token.", nameof(token));
        }

        return new JoinCodeRedemptionResult(JoinCodeRedemptionStatus.Success, token);
    }

    public static JoinCodeRedemptionResult Rejected() =>
        new(JoinCodeRedemptionStatus.Rejected, token: null);

    public static JoinCodeRedemptionResult RateLimited() =>
        new(JoinCodeRedemptionStatus.RateLimited, token: null);

    public override string ToString() => Status.ToString();
}

/// <summary>
/// Owns one verified readable stream and the process-wide active-download reservation associated
/// with it. Disposal releases both exactly once, including when stream disposal fails.
/// </summary>
public sealed class SharedFileReadLease : IAsyncDisposable
{
    private readonly Func<ValueTask> releaseAsync;
    private int disposed;

    public SharedFileReadLease(
        Stream stream,
        long length,
        string displayName,
        DateTimeOffset lastWriteTimeUtc,
        Func<ValueTask> releaseAsync)
    {
        ArgumentNullException.ThrowIfNull(stream);
        ArgumentNullException.ThrowIfNull(releaseAsync);
        ArgumentException.ThrowIfNullOrWhiteSpace(displayName);
        if (!stream.CanRead)
        {
            throw new ArgumentException("The shared-file stream must be readable.", nameof(stream));
        }

        if (length < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(length), "The shared-file length cannot be negative.");
        }

        Stream = stream;
        Length = length;
        DisplayName = displayName;
        LastWriteTimeUtc = lastWriteTimeUtc;
        this.releaseAsync = releaseAsync;
    }

    public Stream Stream { get; }

    public long Length { get; }

    public string DisplayName { get; }

    public DateTimeOffset LastWriteTimeUtc { get; }

    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref disposed, 1) != 0)
        {
            return;
        }

        Exception? streamDisposeException = null;
        try
        {
            await Stream.DisposeAsync().ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            streamDisposeException = ex;
        }

        Exception? releaseException = null;
        try
        {
            await releaseAsync().ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            releaseException = ex;
        }

        if (streamDisposeException is not null && releaseException is not null)
        {
            throw new AggregateException(streamDisposeException, releaseException);
        }

        if (streamDisposeException is not null)
        {
            ExceptionDispatchInfo.Capture(streamDisposeException).Throw();
        }

        if (releaseException is not null)
        {
            ExceptionDispatchInfo.Capture(releaseException).Throw();
        }
    }
}
