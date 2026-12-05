// SPDX-License-Identifier: GPL-3.0-or-later

using WinAirReceiver.Http;

namespace WinAirReceiver.Windows.FileExchange;

internal enum FileExchangeLifecycle
{
    None,
    Active,
    Stopped,
    Expired
}

internal sealed record FileExchangeFileDisplay(string DisplayName, long Length);

internal sealed record FileExchangeUiState(
    FileExchangeLifecycle Lifecycle,
    DateTimeOffset? ExpiresAt,
    bool AllowUploads,
    string? DirectToken,
    string? JoinCode,
    IReadOnlyList<FileExchangeFileDisplay> Files,
    int ActiveDownloads,
    IReadOnlyList<SharedMessageSnapshot> Messages)
{
    public bool IsActive => Lifecycle == FileExchangeLifecycle.Active;

    public static FileExchangeUiState Empty => new(
        FileExchangeLifecycle.None,
        ExpiresAt: null,
        AllowUploads: true,
        DirectToken: null,
        JoinCode: null,
        Files: Array.Empty<FileExchangeFileDisplay>(),
        ActiveDownloads: 0,
        Messages: Array.Empty<SharedMessageSnapshot>());
}

internal sealed record FileExchangeStartResult(bool Succeeded, string? Error);

internal sealed class FileExchangeCoordinator : IFileExchangeProvider, IDisposable
{
    public const int MaxActiveDownloads = 4;
    public const int MaxMessagesPerSession = 100;
    public static readonly TimeSpan DefaultSessionLifetime = TimeSpan.FromMinutes(60);

    private readonly object gate = new();
    private readonly SynchronizationContext uiContext;
    private readonly Func<string> tokenFactory;
    private readonly Func<string> fileIdFactory;
    private readonly Func<string> sessionIdFactory;
    private readonly Func<string> joinCodeFactory;
    private readonly JoinCodeRateLimiter joinCodeRateLimiter = new();
    private ExchangeSession? current;
    private FileExchangeLifecycle lifecycle = FileExchangeLifecycle.None;
    private int generation;
    private int activeLeaseCount;
    private bool disposed;

    public FileExchangeCoordinator(
        SynchronizationContext? uiContext = null,
        Func<string>? tokenFactory = null,
        Func<string>? fileIdFactory = null,
        Func<string>? sessionIdFactory = null,
        Func<string>? joinCodeFactory = null)
    {
        this.uiContext = uiContext ?? SynchronizationContext.Current ?? new SynchronizationContext();
        this.tokenFactory = tokenFactory ?? FileExchangeSecrets.GenerateDirectToken;
        this.fileIdFactory = fileIdFactory ?? FileExchangeSecrets.GenerateFileId;
        this.sessionIdFactory = sessionIdFactory ?? FileExchangeSecrets.GenerateSessionId;
        this.joinCodeFactory = joinCodeFactory ?? FileExchangeSecrets.GenerateJoinCode;
    }

    public event EventHandler? StateChanged;

    public event EventHandler<SharedMessageSnapshot>? MessageReceived;

    public FileExchangeStartResult TryStart(
        IReadOnlyList<string>? paths,
        bool allowUploads,
        DateTimeOffset now,
        TimeSpan? lifetime = null,
        string? customJoinCode = null)
    {
        if (disposed)
        {
            return new FileExchangeStartResult(false, "File exchange is stopping.");
        }

        var validation = SharedFileSelectionValidator.Validate(paths);
        if (!validation.Succeeded)
        {
            return new FileExchangeStartResult(false, validation.Error);
        }

        if (validation.Files.Count == 0 && !allowUploads)
        {
            return new FileExchangeStartResult(false, "Add a file or allow uploads back to this PC.");
        }

        var sessionLifetime = lifetime ?? DefaultSessionLifetime;
        if (sessionLifetime <= TimeSpan.Zero)
        {
            return new FileExchangeStartResult(false, "The exchange lifetime is invalid.");
        }

        var joinCode = string.IsNullOrWhiteSpace(customJoinCode) ? joinCodeFactory() : customJoinCode;
        if (!FileExchangeSecrets.TryNormalizeJoinCode(joinCode, out var normalizedJoinCode))
        {
            return new FileExchangeStartResult(false, "Use 4–12 letters or digits for the join code.");
        }

        var token = tokenFactory();
        var sessionId = sessionIdFactory();
        if (!FileExchangeSecrets.IsValidDirectToken(token)
            || !FileExchangeSecrets.IsValidSessionId(sessionId))
        {
            throw new InvalidOperationException("The exchange credential generator returned an invalid value.");
        }

        var files = validation.Files
            .Select(file => new SelectedFile(
                file.FullPath,
                CreateFileId(),
                file.DisplayName,
                file.Length,
                file.LastWriteTimeUtc))
            .ToArray();
        var newSession = new ExchangeSession(
            ++generation,
            sessionId,
            token,
            normalizedJoinCode,
            now,
            now + sessionLifetime,
            allowUploads,
            files);

        lock (gate)
        {
            if (disposed)
            {
                return new FileExchangeStartResult(false, "File exchange is stopping.");
            }

            current = newSession;
            lifecycle = FileExchangeLifecycle.Active;
        }

        RaiseStateChanged();
        return new FileExchangeStartResult(true, Error: null);
    }

    public FileExchangeStartResult TryUpdateActiveSession(
        IReadOnlyList<string>? paths,
        bool allowUploads,
        DateTimeOffset now)
    {
        if (disposed)
        {
            return new FileExchangeStartResult(false, "File exchange is stopping.");
        }

        var validation = SharedFileSelectionValidator.Validate(paths);
        if (!validation.Succeeded)
        {
            return new FileExchangeStartResult(false, validation.Error);
        }

        lock (gate)
        {
            if (disposed || current is null || now >= current.ExpiresAt)
            {
                return new FileExchangeStartResult(false, "No active exchange session.");
            }

            if (validation.Files.Count == 0 && !allowUploads && current.Messages.Count == 0)
            {
                return new FileExchangeStartResult(false, "Add a file or allow uploads back to this PC.");
            }

            var existingBySignature = new Dictionary<(string Path, long Length, DateTimeOffset LastWrite), string>();
            foreach (var existing in current.Files)
            {
                existingBySignature.TryAdd((existing.FullPath, existing.Length, existing.LastWriteTimeUtc), existing.FileId);
            }

            var updatedFiles = validation.Files
                .Select(file =>
                {
                    var key = (file.FullPath, file.Length, file.LastWriteTimeUtc);
                    var id = existingBySignature.TryGetValue(key, out var existingId) ? existingId : CreateFileId();
                    return new SelectedFile(file.FullPath, id, file.DisplayName, file.Length, file.LastWriteTimeUtc);
                })
                .ToArray();

            current.Files = updatedFiles;
            current.AllowUploads = allowUploads;
        }

        RaiseStateChanged();
        return new FileExchangeStartResult(true, Error: null);
    }

    public FileExchangeMessageResult SubmitMessage(string token, string text, DateTimeOffset now)
    {
        if (!FormUrlEncodedParser.TryNormalizeMessageText(text, out var normalized))
        {
            return FileExchangeMessageResult.Failure(FileExchangeMessageStatus.InvalidText);
        }

        var session = GetActiveSession(now, token, out var expired);
        if (expired)
        {
            RaiseStateChanged();
        }

        if (session is null)
        {
            return FileExchangeMessageResult.Failure(FileExchangeMessageStatus.NotFound);
        }

        SharedMessageSnapshot snapshot;
        lock (gate)
        {
            if (disposed
                || !ReferenceEquals(current, session)
                || !string.Equals(session.Token, token, StringComparison.Ordinal)
                || now >= session.ExpiresAt)
            {
                return FileExchangeMessageResult.Failure(FileExchangeMessageStatus.NotFound);
            }

            if (!session.AllowUploads)
            {
                return FileExchangeMessageResult.Failure(FileExchangeMessageStatus.Forbidden);
            }

            if (session.Messages.Count >= MaxMessagesPerSession)
            {
                return FileExchangeMessageResult.Failure(FileExchangeMessageStatus.TooManyMessages);
            }

            snapshot = new SharedMessageSnapshot(
                CreateFileId(),
                SharedMessageSender.Remote,
                normalized,
                now.ToUniversalTime());
            session.Messages.Add(snapshot);
        }

        RaiseStateChanged();
        RaiseMessageReceived(snapshot);
        return FileExchangeMessageResult.Success(snapshot);
    }

    public FileExchangeMessageResult TrySendFromPc(string text, DateTimeOffset now)
    {
        if (!FormUrlEncodedParser.TryNormalizeMessageText(text, out var normalized))
        {
            return FileExchangeMessageResult.Failure(FileExchangeMessageStatus.InvalidText);
        }

        var session = GetActiveSession(now, token: null, out var expired);
        if (expired)
        {
            RaiseStateChanged();
        }

        if (session is null)
        {
            return FileExchangeMessageResult.Failure(FileExchangeMessageStatus.NotFound);
        }

        SharedMessageSnapshot snapshot;
        lock (gate)
        {
            if (disposed || !ReferenceEquals(current, session) || now >= session.ExpiresAt)
            {
                return FileExchangeMessageResult.Failure(FileExchangeMessageStatus.NotFound);
            }

            if (session.Messages.Count >= MaxMessagesPerSession)
            {
                session.Messages.RemoveAt(0);
            }

            snapshot = new SharedMessageSnapshot(
                CreateFileId(),
                SharedMessageSender.Pc,
                normalized,
                now.ToUniversalTime());
            session.Messages.Add(snapshot);
        }

        RaiseStateChanged();
        return FileExchangeMessageResult.Success(snapshot);
    }

    public void ClearMessages()
    {
        var changed = false;
        lock (gate)
        {
            if (current is not null && current.Messages.Count > 0)
            {
                current.Messages.Clear();
                changed = true;
            }
        }

        if (changed)
        {
            RaiseStateChanged();
        }
    }

    public FileExchangeUiState GetUiState(DateTimeOffset now)
    {
        var session = GetActiveSession(now, token: null, out var expired);
        if (expired)
        {
            RaiseStateChanged();
        }

        lock (gate)
        {
            if (session is null || !ReferenceEquals(current, session))
            {
                return new FileExchangeUiState(
                    lifecycle,
                    ExpiresAt: null,
                    AllowUploads: true,
                    DirectToken: null,
                    JoinCode: null,
                    Files: Array.Empty<FileExchangeFileDisplay>(),
                    ActiveDownloads: 0,
                    Messages: Array.Empty<SharedMessageSnapshot>());
            }

            return CreateUiState(session);
        }
    }

    public void Stop()
    {
        var changed = false;
        lock (gate)
        {
            if (current is not null)
            {
                current = null;
                lifecycle = FileExchangeLifecycle.Stopped;
                changed = true;
            }
        }

        if (changed)
        {
            RaiseStateChanged();
        }
    }

    public string? TryGetActiveDirectToken(DateTimeOffset now)
    {
        var session = GetActiveSession(now, token: null, out var expired);
        if (expired)
        {
            RaiseStateChanged();
        }

        if (session is null)
        {
            return null;
        }

        lock (gate)
        {
            return ReferenceEquals(current, session) && now < session.ExpiresAt
                ? session.Token
                : null;
        }
    }

    public FileExchangeSnapshot? TryGetSnapshot(string token, DateTimeOffset now)
    {
        var session = GetActiveSession(now, token, out var expired);
        if (expired)
        {
            RaiseStateChanged();
        }

        if (session is null)
        {
            return null;
        }

        lock (gate)
        {
            if (!ReferenceEquals(current, session) || now >= session.ExpiresAt)
            {
                return null;
            }

            return new FileExchangeSnapshot(
                session.SessionId,
                session.ExpiresAt,
                session.AllowUploads,
                session.Files
                    .Select(static file => new SharedFileSnapshot(
                        file.FileId,
                        file.DisplayName,
                        file.Length,
                        file.LastWriteTimeUtc))
                    .ToArray(),
                session.Messages.ToArray());
        }
    }

    public async ValueTask<FileExchangeOpenResult> OpenReadAsync(
        string token,
        string fileId,
        DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        var session = GetActiveSession(now, token, out var expired);
        if (expired)
        {
            RaiseStateChanged();
        }

        if (session is null)
        {
            return FileExchangeOpenResult.Failure(expired
                ? FileExchangeOpenStatus.Expired
                : FileExchangeOpenStatus.NotFound);
        }

        SelectedFile? selectedFile;
        lock (gate)
        {
            if (!ReferenceEquals(current, session)
                || !string.Equals(session.Token, token, StringComparison.Ordinal))
            {
                return FileExchangeOpenResult.Failure(FileExchangeOpenStatus.NotFound);
            }

            selectedFile = session.Files.FirstOrDefault(file =>
                string.Equals(file.FileId, fileId, StringComparison.Ordinal));
            if (selectedFile is null)
            {
                return FileExchangeOpenResult.Failure(FileExchangeOpenStatus.NotFound);
            }

            if (activeLeaseCount >= MaxActiveDownloads)
            {
                return FileExchangeOpenResult.Failure(FileExchangeOpenStatus.TooManyDownloads);
            }

            activeLeaseCount++;
            session.ActiveDownloads++;
        }

        FileStream? stream = null;
        var reservationOwnedByLease = false;
        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            stream = new FileStream(
                selectedFile.FullPath,
                FileMode.Open,
                FileAccess.Read,
                FileShare.Read,
                128 * 1024,
                FileOptions.Asynchronous | FileOptions.SequentialScan);
            cancellationToken.ThrowIfCancellationRequested();

            var info = new FileInfo(selectedFile.FullPath);
            if (!info.Exists)
            {
                return FileExchangeOpenResult.Failure(FileExchangeOpenStatus.Changed);
            }

            var currentLength = info.Length;
            var currentLastWriteTimeUtc = new DateTimeOffset(
                DateTime.SpecifyKind(info.LastWriteTimeUtc, DateTimeKind.Utc));
            if (currentLength != selectedFile.Length
                || currentLastWriteTimeUtc != selectedFile.LastWriteTimeUtc)
            {
                return FileExchangeOpenResult.Failure(FileExchangeOpenStatus.Changed);
            }

            var lease = new SharedFileReadLease(
                stream,
                selectedFile.Length,
                selectedFile.DisplayName,
                selectedFile.LastWriteTimeUtc,
                () => ReleaseLeaseAsync(session));
            stream = null;
            reservationOwnedByLease = true;
            return FileExchangeOpenResult.Success(lease);
        }
        catch (FileNotFoundException)
        {
            return FileExchangeOpenResult.Failure(FileExchangeOpenStatus.Changed);
        }
        catch (DirectoryNotFoundException)
        {
            return FileExchangeOpenResult.Failure(FileExchangeOpenStatus.Changed);
        }
        catch (UnauthorizedAccessException)
        {
            return FileExchangeOpenResult.Failure(FileExchangeOpenStatus.Unavailable);
        }
        catch (IOException)
        {
            return FileExchangeOpenResult.Failure(FileExchangeOpenStatus.Unavailable);
        }
        catch (ArgumentException)
        {
            return FileExchangeOpenResult.Failure(FileExchangeOpenStatus.Unavailable);
        }
        finally
        {
            if (stream is not null)
            {
                await stream.DisposeAsync().ConfigureAwait(false);
            }

            if (!reservationOwnedByLease)
            {
                ReleaseLease(session);
            }
        }
    }

    public JoinCodeRedemptionResult RedeemJoinCode(
        string code,
        string? remoteIp,
        DateTimeOffset now)
    {
        if (!joinCodeRateLimiter.TryConsume(remoteIp, now))
        {
            return JoinCodeRedemptionResult.RateLimited();
        }

        var session = GetActiveSession(now, token: null, out var expired);
        if (expired)
        {
            RaiseStateChanged();
        }

        if (session is null || !FileExchangeSecrets.AreJoinCodesEqual(code, session.JoinCode))
        {
            return JoinCodeRedemptionResult.Rejected();
        }

        lock (gate)
        {
            return ReferenceEquals(current, session) && now < session.ExpiresAt
                ? JoinCodeRedemptionResult.Success(session.Token)
                : JoinCodeRedemptionResult.Rejected();
        }
    }

    public void Dispose()
    {
        lock (gate)
        {
            if (disposed)
            {
                return;
            }

            disposed = true;
            current = null;
            lifecycle = FileExchangeLifecycle.Stopped;
        }

        RaiseStateChanged();
    }

    private string CreateFileId()
    {
        var value = fileIdFactory();
        if (!FileExchangeSecrets.IsValidFileId(value))
        {
            throw new InvalidOperationException("The exchange file-id generator returned an invalid value.");
        }

        return value;
    }

    private ExchangeSession? GetActiveSession(DateTimeOffset now, string? token, out bool expired)
    {
        expired = false;
        lock (gate)
        {
            if (disposed || current is null)
            {
                return null;
            }

            if (now >= current.ExpiresAt)
            {
                current = null;
                lifecycle = FileExchangeLifecycle.Expired;
                expired = true;
                return null;
            }

            return token is null || string.Equals(current.Token, token, StringComparison.Ordinal)
                ? current
                : null;
        }
    }

    private FileExchangeUiState CreateUiState(ExchangeSession session)
    {
        return new FileExchangeUiState(
            FileExchangeLifecycle.Active,
            session.ExpiresAt,
            session.AllowUploads,
            session.Token,
            session.JoinCode,
            session.Files
                .Select(static file => new FileExchangeFileDisplay(file.DisplayName, file.Length))
                .ToArray(),
            session.ActiveDownloads,
            session.Messages.ToArray());
    }

    private ValueTask ReleaseLeaseAsync(ExchangeSession session)
    {
        ReleaseLease(session);
        return ValueTask.CompletedTask;
    }

    private void ReleaseLease(ExchangeSession session)
    {
        lock (gate)
        {
            if (session.ActiveDownloads > 0)
            {
                session.ActiveDownloads--;
            }

            if (activeLeaseCount > 0)
            {
                activeLeaseCount--;
            }
        }

        RaiseStateChanged();
    }

    private void RaiseStateChanged()
    {
        var handler = StateChanged;
        if (handler is null)
        {
            return;
        }

        uiContext.Post(_ => handler(this, EventArgs.Empty), null);
    }

    private void RaiseMessageReceived(SharedMessageSnapshot message)
    {
        var handler = MessageReceived;
        if (handler is null)
        {
            return;
        }

        uiContext.Post(_ => handler(this, message), null);
    }

    private sealed class ExchangeSession(
        int generation,
        string sessionId,
        string token,
        string joinCode,
        DateTimeOffset createdAt,
        DateTimeOffset expiresAt,
        bool allowUploads,
        IReadOnlyList<SelectedFile> files)
    {
        public int Generation { get; } = generation;

        public string SessionId { get; } = sessionId;

        public string Token { get; } = token;

        public string JoinCode { get; } = joinCode;

        public DateTimeOffset CreatedAt { get; } = createdAt;

        public DateTimeOffset ExpiresAt { get; } = expiresAt;

        public bool AllowUploads { get; set; } = allowUploads;

        public IReadOnlyList<SelectedFile> Files { get; set; } = files;

        public List<SharedMessageSnapshot> Messages { get; } = [];

        public int ActiveDownloads { get; set; }
    }

    private sealed record SelectedFile(
        string FullPath,
        string FileId,
        string DisplayName,
        long Length,
        DateTimeOffset LastWriteTimeUtc);
}
