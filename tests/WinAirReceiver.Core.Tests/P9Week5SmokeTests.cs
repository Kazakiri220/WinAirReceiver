// SPDX-License-Identifier: GPL-3.0-or-later

using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Text;
using WinAirReceiver.Diagnostics;
using WinAirReceiver.Http;
using WinAirReceiver.Mdns;

namespace WinAirReceiver.Core.Tests;

public static class P9Week5SmokeTests
{
    private const string Token = "AAECAwQFBgcICQoLDA0ODxAREhMUFRYX";
    private const string FileId = "AAECAwQFBgcICQoL";
    private const string OtherFileId = "AQIDBAUGBwgJCgsM";
    private const string Code = "000G40R40M";

    public static async Task<bool> SuccessfulJoinKeepsKnownSecretsOutOfJsonLogsAsync()
    {
        var provider = new TestFileExchangeProvider(allowUploads: true);
        var logger = new TestStructuredLogger();
        var response = await WithServerAsync(provider, new ScenarioUploadHandler(), false, async port =>
        {
            var body = Encoding.ASCII.GetBytes("code=000G40R40M");
            return await SendAsync(
                port,
                "POST",
                "/exchange/join",
                [
                    ("Content-Type", "application/x-www-form-urlencoded"),
                    ("Content-Length", body.Length.ToString())
                ],
                body).ConfigureAwait(false);
        }, logger).ConfigureAwait(false);

        var location = "/x/" + Token + "/";
        var jsonLines = string.Join('\n', logger.Events.Select(JsonLineLogFormatter.Format));
        return response.StatusCode == 303
            && response.Header("Location") == location
            && !jsonLines.Contains(Token, StringComparison.Ordinal)
            && !jsonLines.Contains(Code, StringComparison.Ordinal)
            && !jsonLines.Contains(location, StringComparison.Ordinal);
    }

    public static bool ActiveHttpAdvertisementContainsOnlyBaseMetadata()
    {
        var profile = MdnsServiceProfile.CreateHttp(
            "AABBCCDDEEFF",
            "Windows AirPlay",
            IPAddress.Parse("192.168.50.194"),
            8080);
        var publisher = new MdnsPublisher(profile, new TestStructuredLogger());
        var before = publisher.BuildResponseForTest();

        _ = new FileExchangeSnapshot(
            "session-not-for-mdns",
            DateTimeOffset.UtcNow.AddMinutes(5),
            true,
            [new SharedFileSnapshot(FileId, "selected-fixture.txt", 123456, DateTimeOffset.UnixEpoch)]);
        var after = publisher.BuildResponseForTest();
        publisher.DisposeAsync().GetAwaiter().GetResult();

        var answers = DnsPacketReader.ReadAnswers(after);
        var txt = answers
            .Where(static answer => answer.Type == 16)
            .SelectMany(static answer => ReadTxtRecords(answer.Data))
            .ToArray();
        var packetText = Encoding.UTF8.GetString(after);
        return before.SequenceEqual(after)
            && answers.Count == 4
            && txt.SequenceEqual(["path=/"], StringComparer.Ordinal)
            && !packetText.Contains(Token, StringComparison.Ordinal)
            && !packetText.Contains(Code, StringComparison.Ordinal)
            && !packetText.Contains("session-not-for-mdns", StringComparison.Ordinal)
            && !packetText.Contains("selected-fixture.txt", StringComparison.Ordinal)
            && !packetText.Contains("123456", StringComparison.Ordinal);
    }

    public static async Task<bool> DisconnectingDownloadsReleaseLeasesAndKeepListenerUsableAsync()
    {
        foreach (var boundary in Enum.GetValues<DisconnectBoundary>())
        {
            if (!await DisconnectOnceAsync(boundary).ConfigureAwait(false))
            {
                return false;
            }
        }

        return true;
    }

    public static async Task<bool> InjectedProgressTimeoutReleasesLeaseAsync()
    {
        var readReleaseCount = 0;
        var readLease = CreateLease(
            new NoProgressReadStream(),
            1,
            () => Interlocked.Increment(ref readReleaseCount));
        var readBody = new FileSliceResponseBody(readLease, 0, 1, TimeSpan.FromMilliseconds(60));
        var readClock = Stopwatch.StartNew();
        var readTimedOut = await ThrowsTimeoutAsync(readBody.WriteToAsync(Stream.Null, CancellationToken.None)).ConfigureAwait(false);
        await readBody.DisposeAsync().ConfigureAwait(false);

        var writeReleaseCount = 0;
        var writeLease = CreateLease(
            new MemoryStream([0x42]),
            1,
            () => Interlocked.Increment(ref writeReleaseCount));
        var writeBody = new FileSliceResponseBody(writeLease, 0, 1, TimeSpan.FromMilliseconds(60));
        var writeTimedOut = await ThrowsTimeoutAsync(
            writeBody.WriteToAsync(new NoProgressWriteStream(), CancellationToken.None)).ConfigureAwait(false);
        await writeBody.DisposeAsync().ConfigureAwait(false);

        return readTimedOut
            && writeTimedOut
            && readReleaseCount == 1
            && writeReleaseCount == 1
            && readClock.Elapsed < TimeSpan.FromSeconds(2);
    }

    public static async Task<bool> HostileFileRequestsReturnGenericNotFoundWithoutLookupAsync()
    {
        var provider = new TestFileExchangeProvider(allowUploads: false);
        var responses = await WithServerAsync(provider, new ScenarioUploadHandler(), false, async port =>
        {
            var unknownId = await SendAsync(
                port,
                "GET",
                $"/x/{Token}/files/{OtherFileId}/sibling.txt",
                [],
                []).ConfigureAwait(false);
            var rawTraversal = await SendAsync(
                port,
                "GET",
                $"/x/{Token}/files/{FileId}/../sibling.txt",
                [],
                []).ConfigureAwait(false);
            var encodedTraversal = await SendAsync(
                port,
                "GET",
                $"/x/{Token}/files/{FileId}/%2e%2e%2fsibling.txt",
                [],
                []).ConfigureAwait(false);
            var backslash = await SendAsync(
                port,
                "GET",
                $"/x/{Token}/files/{FileId}/..%5Csibling.txt",
                [],
                []).ConfigureAwait(false);
            return new[] { unknownId, rawTraversal, encodedTraversal, backslash };
        }).ConfigureAwait(false);

        return responses.All(static response => response.StatusCode == 404 && response.BodyText == "Not found.")
            && provider.OpenCount == 0;
    }

    public static async Task<bool> TokenMultipartUploadUsesExistingHandlerMappingsAsync()
    {
        var provider = new TestFileExchangeProvider(allowUploads: true);
        var handler = new ScenarioUploadHandler();
        var result = await WithServerAsync(provider, handler, false, async port =>
        {
            const string boundary = "P9W5";
            var malformedBody = Encoding.UTF8.GetBytes(
                $"--{boundary}\r\nContent-Disposition: form-data; name=\"file\"; filename=\"first.txt\"\r\n\r\nfirst\r\n");
            handler.Scenario = UploadScenario.ReadAndStore;
            var malformed = await SendAsync(
                port,
                "POST",
                $"/x/{Token}/upload",
                [
                    ("Content-Type", $"multipart/form-data; boundary={boundary}"),
                    ("Content-Length", malformedBody.Length.ToString())
                ],
                malformedBody).ConfigureAwait(false);

            var additionalBody = Encoding.UTF8.GetBytes(MultipartBody(
                boundary,
                "Content-Disposition: form-data; name=\"file\"; filename=\"first.txt\"\r\n\r\nfirst",
                "Content-Disposition: form-data; name=\"file\"; filename=\"second.txt\"\r\n\r\nsecond"));
            handler.Scenario = UploadScenario.ReadAndStore;
            var additional = await SendAsync(
                port,
                "POST",
                $"/x/{Token}/upload",
                [
                    ("Content-Type", $"multipart/form-data; boundary={boundary}"),
                    ("Content-Length", additionalBody.Length.ToString())
                ],
                additionalBody).ConfigureAwait(false);

            handler.Scenario = UploadScenario.Busy;
            var busy = await SendAsync(port, "POST", $"/x/{Token}/upload", MultipartHeaders(boundary, 0), []).ConfigureAwait(false);
            handler.Scenario = UploadScenario.InsufficientStorage;
            var insufficient = await SendAsync(port, "POST", $"/x/{Token}/upload", MultipartHeaders(boundary, 0), []).ConfigureAwait(false);
            handler.Scenario = UploadScenario.StorageUnavailable;
            var unavailable = await SendAsync(port, "POST", $"/x/{Token}/upload", MultipartHeaders(boundary, 0), []).ConfigureAwait(false);

            handler.Scenario = UploadScenario.ReadAndStore;
            var abortRelease = handler.GetReleaseSignal(handler.MultipartCalls + 1);
            var abortedBody = Encoding.UTF8.GetBytes(MultipartBody(
                boundary,
                "Content-Disposition: form-data; name=\"file\"; filename=\"abort.txt\"\r\n\r\npartial-content"));
            var abortRequest = Encoding.ASCII.GetBytes(
                "POST /x/" + Token + "/upload HTTP/1.1\r\n"
                + "Host: 127.0.0.1\r\n"
                + $"Content-Type: multipart/form-data; boundary={boundary}\r\n"
                + $"Content-Length: {abortedBody.Length + 32}\r\n\r\n");
            using (var client = new TcpClient())
            {
                await client.ConnectAsync(IPAddress.Loopback, port).ConfigureAwait(false);
                await using var stream = client.GetStream();
                await stream.WriteAsync(abortRequest).ConfigureAwait(false);
                await stream.WriteAsync(abortedBody.AsMemory(0, abortedBody.Length / 2)).ConfigureAwait(false);
                await stream.FlushAsync().ConfigureAwait(false);
                client.Client.LingerState = new LingerOption(true, 0);
            }

            var aborted = await abortRelease.Task.WaitAsync(TimeSpan.FromSeconds(3)).ConfigureAwait(false);
            var healthy = await SendAsync(port, "GET", $"/x/{Token}/", [], []).ConfigureAwait(false);
            return malformed.StatusCode == 400
                && additional.StatusCode == 201
                && handler.AdditionalFilePartIgnored
                && handler.LastBody.SequenceEqual("first"u8.ToArray())
                && busy.StatusCode == 503
                && insufficient.StatusCode == 507
                && unavailable.StatusCode == 503
                && aborted
                && healthy.StatusCode == 200
                && handler.UsedP6MultipartReader;
        }).ConfigureAwait(false);

        return result;
    }

    private static async Task<bool> DisconnectOnceAsync(DisconnectBoundary boundary)
    {
        const long length = 8L * 1024 * 1024;
        var provider = new TestFileExchangeProvider(
            allowUploads: false,
            length,
            () => new DelayedPatternReadStream(length, TimeSpan.FromMilliseconds(1)));
        var serverPort = GetFreeTcpPort();
        var logger = new TestStructuredLogger();
        var server = new HttpServer(
            IPAddress.Loopback,
            serverPort,
            logger,
            new ScenarioUploadHandler(),
            fileUploadEnabled: false,
            fileExchangeProvider: provider);
        using var cancellation = new CancellationTokenSource(TimeSpan.FromSeconds(12));
        var serverTask = server.RunAsync(cancellation.Token);
        try
        {
            await WaitForPortAsync(serverPort, cancellation.Token).ConfigureAwait(false);
            using (var client = new TcpClient())
            {
                client.ReceiveBufferSize = 1024;
                await client.ConnectAsync(IPAddress.Loopback, serverPort, cancellation.Token).ConfigureAwait(false);
                await using var stream = client.GetStream();
                var request = Encoding.ASCII.GetBytes(
                    $"GET /x/{Token}/files/{FileId}/disconnect.bin HTTP/1.1\r\nHost: 127.0.0.1\r\n\r\n");
                await stream.WriteAsync(request, cancellation.Token).ConfigureAwait(false);
                await stream.FlushAsync(cancellation.Token).ConfigureAwait(false);
                var response = await ReadHeadersAsync(stream, cancellation.Token).ConfigureAwait(false);
                if (response.StatusCode != 200 || response.ContentLength != length)
                {
                    return false;
                }

                var bodyAlreadyRead = response.BodyPrefix.Length;
                var targetRead = boundary switch
                {
                    DisconnectBoundary.Headers => 0L,
                    DisconnectBoundary.Early => 1L,
                    DisconnectBoundary.Middle => 128 * 1024L,
                    DisconnectBoundary.Final => length - 1,
                    _ => 0L
                };
                if (bodyAlreadyRead < targetRead)
                {
                    await ReadExactlyAsync(stream, targetRead - bodyAlreadyRead, cancellation.Token).ConfigureAwait(false);
                }

                client.Client.LingerState = new LingerOption(true, 0);
            }

            var released = await provider.ReleaseSignal.Task.WaitAsync(TimeSpan.FromSeconds(3)).ConfigureAwait(false);
            var healthy = await SendAsync(
                serverPort,
                "GET",
                $"/x/{Token}/",
                [],
                []).ConfigureAwait(false);
            return released
                && provider.ReleaseCount == 1
                && healthy.StatusCode == 200;
        }
        finally
        {
            cancellation.Cancel();
            await IgnoreExpectedShutdownAsync(serverTask).ConfigureAwait(false);
        }
    }

    private static async Task<bool> ThrowsTimeoutAsync(ValueTask operation)
    {
        try
        {
            await operation.ConfigureAwait(false);
            return false;
        }
        catch (TimeoutException)
        {
            return true;
        }
    }

    private static SharedFileReadLease CreateLease(Stream stream, long length, Action release)
    {
        return new SharedFileReadLease(
            stream,
            length,
            "data.bin",
            DateTimeOffset.UnixEpoch,
            () =>
            {
                release();
                return ValueTask.CompletedTask;
            });
    }

    private static async Task<T> WithServerAsync<T>(
        TestFileExchangeProvider provider,
        IUploadHandler handler,
        bool fileUploadEnabled,
        Func<int, Task<T>> action,
        TestStructuredLogger? logger = null,
        long maxUploadBytes = HttpServer.DefaultMaxUploadBytes)
    {
        var port = GetFreeTcpPort();
        logger ??= new TestStructuredLogger();
        var server = new HttpServer(
            IPAddress.Loopback,
            port,
            logger,
            handler,
            fileUploadEnabled,
            maxUploadBytes: maxUploadBytes,
            fileExchangeProvider: provider);
        using var cancellation = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        var serverTask = server.RunAsync(cancellation.Token);
        try
        {
            await WaitForPortAsync(port, cancellation.Token).ConfigureAwait(false);
            return await action(port).ConfigureAwait(false);
        }
        finally
        {
            cancellation.Cancel();
            await IgnoreExpectedShutdownAsync(serverTask).ConfigureAwait(false);
        }
    }

    private static async Task<WireResponse> SendAsync(
        int port,
        string method,
        string target,
        IReadOnlyList<(string Name, string Value)> headers,
        byte[] body)
    {
        using var client = new TcpClient();
        await client.ConnectAsync(IPAddress.Loopback, port).ConfigureAwait(false);
        await using var stream = client.GetStream();
        var request = new StringBuilder()
            .Append(method)
            .Append(' ')
            .Append(target)
            .Append(" HTTP/1.1\r\nHost: 127.0.0.1\r\n");
        foreach (var (name, value) in headers)
        {
            request.Append(name).Append(": ").Append(value).Append("\r\n");
        }

        request.Append("\r\n");
        await stream.WriteAsync(Encoding.ASCII.GetBytes(request.ToString())).ConfigureAwait(false);
        if (body.Length > 0)
        {
            await stream.WriteAsync(body).ConfigureAwait(false);
        }

        await stream.FlushAsync().ConfigureAwait(false);
        using var response = new MemoryStream();
        var buffer = new byte[4096];
        while (true)
        {
            var read = await stream.ReadAsync(buffer).ConfigureAwait(false);
            if (read == 0)
            {
                break;
            }

            response.Write(buffer, 0, read);
        }

        return WireResponse.Parse(response.ToArray());
    }

    private static async Task<HeaderResponse> ReadHeadersAsync(NetworkStream stream, CancellationToken cancellationToken)
    {
        using var buffer = new MemoryStream();
        var readBuffer = new byte[4096];
        while (true)
        {
            var read = await stream.ReadAsync(readBuffer, cancellationToken).ConfigureAwait(false);
            if (read == 0)
            {
                throw new EndOfStreamException("HTTP response ended before headers.");
            }

            buffer.Write(readBuffer, 0, read);
            var bytes = buffer.GetBuffer().AsSpan(0, checked((int)buffer.Length));
            var separator = FindHeaderEnd(bytes);
            if (separator < 0)
            {
                continue;
            }

            var headerText = Encoding.ASCII.GetString(bytes[..separator]);
            var lines = headerText.Split("\r\n", StringSplitOptions.None);
            var status = int.Parse(lines[0].Split(' ', StringSplitOptions.RemoveEmptyEntries)[1]);
            long contentLength = 0;
            foreach (var line in lines.Skip(1))
            {
                var colon = line.IndexOf(':');
                if (colon > 0 && string.Equals(line[..colon], "Content-Length", StringComparison.OrdinalIgnoreCase))
                {
                    contentLength = long.Parse(line[(colon + 1)..].Trim());
                }
            }

            return new HeaderResponse(status, contentLength, bytes[(separator + 4)..].ToArray());
        }
    }

    private static async Task ReadExactlyAsync(NetworkStream stream, long count, CancellationToken cancellationToken)
    {
        var buffer = new byte[16 * 1024];
        while (count > 0)
        {
            var read = await stream.ReadAsync(buffer.AsMemory(0, (int)Math.Min(buffer.Length, count)), cancellationToken).ConfigureAwait(false);
            if (read == 0)
            {
                throw new EndOfStreamException("HTTP response ended before the requested body boundary.");
            }

            count -= read;
        }
    }

    private static int FindHeaderEnd(ReadOnlySpan<byte> bytes)
    {
        for (var index = 0; index <= bytes.Length - 4; index++)
        {
            if (bytes[index] == '\r'
                && bytes[index + 1] == '\n'
                && bytes[index + 2] == '\r'
                && bytes[index + 3] == '\n')
            {
                return index;
            }
        }

        return -1;
    }

    private static IReadOnlyList<(string Name, string Value)> MultipartHeaders(string boundary, int length)
    {
        return [
            ("Content-Type", $"multipart/form-data; boundary={boundary}"),
            ("Content-Length", length.ToString())
        ];
    }

    private static string MultipartBody(string boundary, params string[] parts)
    {
        var builder = new StringBuilder();
        foreach (var part in parts)
        {
            builder.Append("--").Append(boundary).Append("\r\n");
            builder.Append(part).Append("\r\n");
        }

        builder.Append("--").Append(boundary).Append("--\r\n");
        return builder.ToString();
    }

    private static int GetFreeTcpPort()
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        listener.Stop();
        return port;
    }

    private static async Task WaitForPortAsync(int port, CancellationToken cancellationToken)
    {
        for (var attempt = 0; attempt < 50; attempt++)
        {
            try
            {
                using var client = new TcpClient();
                await client.ConnectAsync(IPAddress.Loopback, port, cancellationToken).ConfigureAwait(false);
                return;
            }
            catch (SocketException)
            {
                await Task.Delay(20, cancellationToken).ConfigureAwait(false);
            }
        }

        throw new TimeoutException("The W5 HTTP test server did not start listening.");
    }

    private static async Task IgnoreExpectedShutdownAsync(Task serverTask)
    {
        try
        {
            await serverTask.ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
        }
        catch (SocketException)
        {
        }
    }

    private static IEnumerable<string> ReadTxtRecords(byte[] data)
    {
        var offset = 0;
        while (offset < data.Length)
        {
            var length = data[offset++];
            if (offset + length > data.Length)
            {
                yield break;
            }

            yield return Encoding.UTF8.GetString(data, offset, length);
            offset += length;
        }
    }

    private enum DisconnectBoundary
    {
        Headers,
        Early,
        Middle,
        Final
    }

    private enum UploadScenario
    {
        ReadAndStore,
        Busy,
        InsufficientStorage,
        StorageUnavailable
    }

    private sealed class TestFileExchangeProvider(
        bool allowUploads,
        long length = 5,
        Func<Stream>? streamFactory = null) : IFileExchangeProvider
    {
        private readonly object leaseGate = new();
        private readonly Func<Stream>? streamFactory = streamFactory;
        private int activeLeaseCount;
        private int openCount;
        private int releaseCount;

        public FileExchangeSnapshot? Snapshot { get; set; } = new(
            "session",
            DateTimeOffset.UtcNow.AddMinutes(5),
            allowUploads,
            [new SharedFileSnapshot(FileId, "selected.txt", length, DateTimeOffset.UnixEpoch)]);

        public int OpenCount => Volatile.Read(ref openCount);

        public int ReleaseCount => Volatile.Read(ref releaseCount);

        public TaskCompletionSource<bool> ReleaseSignal { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public FileExchangeSnapshot? TryGetSnapshot(string token, DateTimeOffset now)
        {
            return string.Equals(token, Token, StringComparison.Ordinal) ? Snapshot : null;
        }

        public ValueTask<FileExchangeOpenResult> OpenReadAsync(
            string token,
            string fileId,
            DateTimeOffset now,
            CancellationToken cancellationToken)
        {
            Interlocked.Increment(ref openCount);
            if (!string.Equals(token, Token, StringComparison.Ordinal)
                || !string.Equals(fileId, FileId, StringComparison.Ordinal)
                || Snapshot is null)
            {
                return ValueTask.FromResult(FileExchangeOpenResult.Failure(FileExchangeOpenStatus.NotFound));
            }

            lock (leaseGate)
            {
                activeLeaseCount++;
            }

            var metadata = Snapshot.Files.Single(file => file.FileId == FileId);
            var stream = streamFactory?.Invoke() ?? new MemoryStream(Encoding.ASCII.GetBytes("data!"));
            var lease = new SharedFileReadLease(
                stream,
                metadata.Length,
                metadata.DisplayName,
                metadata.LastWriteTimeUtc,
                () =>
                {
                    Interlocked.Increment(ref releaseCount);
                    lock (leaseGate)
                    {
                        activeLeaseCount = Math.Max(0, activeLeaseCount - 1);
                    }

                    ReleaseSignal.TrySetResult(true);
                    return ValueTask.CompletedTask;
                });
            return ValueTask.FromResult(FileExchangeOpenResult.Success(lease));
        }

        public JoinCodeRedemptionResult RedeemJoinCode(string code, string? remoteIp, DateTimeOffset now)
        {
            return Snapshot is not null
                && now < Snapshot.ExpiresAt
                && FileExchangeSecrets.AreJoinCodesEqual(code, Code)
                ? JoinCodeRedemptionResult.Success(Token)
                : JoinCodeRedemptionResult.Rejected();
        }
    }

    private sealed class ScenarioUploadHandler : IUploadHandler, IMultipartUploadHandler
    {
        public UploadScenario Scenario { get; set; } = UploadScenario.ReadAndStore;

        private readonly object releaseGate = new();
        private readonly Dictionary<int, TaskCompletionSource<bool>> releaseSignals = [];
        private int multipartCalls;

        public int MultipartCalls => Volatile.Read(ref multipartCalls);

        public bool UsedP6MultipartReader { get; private set; }

        public bool AdditionalFilePartIgnored { get; private set; }

        public byte[] LastBody { get; private set; } = [];

        public TaskCompletionSource<bool> GetReleaseSignal(int callNumber)
        {
            lock (releaseGate)
            {
                if (!releaseSignals.TryGetValue(callNumber, out var signal))
                {
                    signal = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
                    releaseSignals.Add(callNumber, signal);
                }

                return signal;
            }
        }

        public Task<UploadOutcome> HandleUploadAsync(UploadRequest request, Stream content, CancellationToken cancellationToken)
        {
            return Task.FromResult(UploadOutcome.Rejected(UploadRejectCode.BadRequest, "Raw upload is not part of this test."));
        }

        public async Task<UploadOutcome> HandleMultipartUploadAsync(
            MultipartUploadRequest request,
            MultipartUploadContentReader contentReader,
            CancellationToken cancellationToken)
        {
            var callNumber = Interlocked.Increment(ref multipartCalls);
            try
            {
                if (Scenario != UploadScenario.ReadAndStore)
                {
                    return UploadOutcome.Rejected(
                        Scenario switch
                        {
                            UploadScenario.Busy => UploadRejectCode.Busy,
                            UploadScenario.InsufficientStorage => UploadRejectCode.InsufficientStorage,
                            _ => UploadRejectCode.StorageUnavailable
                        },
                        Scenario.ToString());
                }

                await using var target = new MemoryStream();
                var parsed = await contentReader(target, cancellationToken).ConfigureAwait(false);
                UsedP6MultipartReader = true;
                AdditionalFilePartIgnored = parsed.AdditionalFilePartEncountered;
                LastBody = target.ToArray();
                return UploadOutcome.Stored(parsed.File.SuggestedFileName, parsed.File.BytesWritten) with
                {
                    AdditionalFilePartsIgnored = parsed.AdditionalFilePartEncountered
                };
            }
            finally
            {
                lock (releaseGate)
                {
                    if (releaseSignals.TryGetValue(callNumber, out var signal))
                    {
                        signal.TrySetResult(true);
                    }
                }
            }
        }
    }

    private sealed class DelayedPatternReadStream(long length, TimeSpan delay) : Stream
    {
        private long position;

        public override bool CanRead => true;

        public override bool CanSeek => true;

        public override bool CanWrite => false;

        public override long Length => length;

        public override long Position
        {
            get => position;
            set => Seek(value, SeekOrigin.Begin);
        }

        public override void Flush()
        {
        }

        public override int Read(byte[] buffer, int offset, int count)
        {
            return ReadAsync(buffer.AsMemory(offset, count)).AsTask().GetAwaiter().GetResult();
        }

        public async override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            await Task.Delay(delay, cancellationToken).ConfigureAwait(false);
            if (position >= length || buffer.Length == 0)
            {
                return 0;
            }

            var count = (int)Math.Min(buffer.Length, length - position);
            for (var index = 0; index < count; index++)
            {
                buffer.Span[index] = (byte)((position + index) % 251);
            }

            position += count;
            return count;
        }

        public override long Seek(long offset, SeekOrigin origin)
        {
            var next = origin switch
            {
                SeekOrigin.Begin => offset,
                SeekOrigin.Current => checked(position + offset),
                SeekOrigin.End => checked(length + offset),
                _ => throw new ArgumentOutOfRangeException(nameof(origin))
            };
            if (next < 0 || next > length)
            {
                throw new IOException("Invalid stream position.");
            }

            position = next;
            return position;
        }

        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }

    private sealed class NoProgressReadStream : Stream
    {
        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => 1;
        public override long Position { get; set; }
        public override void Flush() { }
        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
            => new(WaitAsync(cancellationToken));
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        private static async Task<int> WaitAsync(CancellationToken cancellationToken)
        {
            await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken).ConfigureAwait(false);
            return 0;
        }
    }

    private sealed class NoProgressWriteStream : Stream
    {
        public override bool CanRead => false;
        public override bool CanSeek => false;
        public override bool CanWrite => true;
        public override long Length => 0;
        public override long Position { get; set; }
        public override void Flush() { }
        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        public override ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default)
            => new(WaitAsync(cancellationToken));

        private static async Task WaitAsync(CancellationToken cancellationToken)
        {
            await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken).ConfigureAwait(false);
        }
    }

    private sealed record HeaderResponse(int StatusCode, long ContentLength, byte[] BodyPrefix);

    private sealed record WireResponse(int StatusCode, IReadOnlyDictionary<string, string> Headers, byte[] Body)
    {
        public string? Header(string name) => Headers.TryGetValue(name, out var value) ? value : null;

        public string BodyText => Encoding.UTF8.GetString(Body);

        public static WireResponse Parse(byte[] bytes)
        {
            var separator = FindHeaderEnd(bytes);
            if (separator < 0)
            {
                throw new InvalidOperationException("HTTP response did not contain a header terminator.");
            }

            var headerText = Encoding.ASCII.GetString(bytes, 0, separator);
            var lines = headerText.Split("\r\n", StringSplitOptions.None);
            var status = int.Parse(lines[0].Split(' ', StringSplitOptions.RemoveEmptyEntries)[1]);
            var headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var line in lines.Skip(1))
            {
                var colon = line.IndexOf(':');
                if (colon > 0)
                {
                    headers[line[..colon]] = line[(colon + 1)..].Trim();
                }
            }

            return new WireResponse(status, headers, bytes[(separator + 4)..]);
        }
    }
}
