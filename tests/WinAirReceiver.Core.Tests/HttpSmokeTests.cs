// SPDX-License-Identifier: GPL-3.0-or-later

using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using WinAirReceiver.Diagnostics;
using WinAirReceiver.Http;

namespace WinAirReceiver.Core.Tests;

public static class HttpSmokeTests
{
    public static bool SanitizesHostileUploadFilenames()
    {
        var generated = FileNameSanitizer.SanitizeOrGenerate(null, new DateTimeOffset(2026, 7, 10, 12, 30, 0, TimeSpan.Zero), 0x1a2b);
        var cases = new Dictionary<string, string>
        {
            ["../../etc/passwd"] = "passwd.bin",
            ["..\\..\\photo.jpg"] = "photo.jpg",
            ["CON"] = "_CON.bin",
            ["com1.txt"] = "_com1.txt",
            ["evil."] = "evil.bin",
            ["bad<>:\"|?*.txt"] = "bad_______.txt",
            ["name\u202efile.txt"] = "namefile.txt",
            ["no-extension"] = "no-extension.bin"
        };

        return generated == "upload-20260710-123000-1a2b.bin"
            && cases.All(pair => FileNameSanitizer.SanitizeOrGenerate(pair.Key) == pair.Value)
            && Encoding.UTF8.GetByteCount(FileNameSanitizer.SanitizeOrGenerate(new string('你', 100) + ".txt")) > 0;
    }

    public static async Task<bool> StoresRawPutBodyAsync()
    {
        var port = GetFreeTcpPort();
        var logger = new TestStructuredLogger();
        var handler = new RecordingUploadHandler();
        var server = new HttpServer(IPAddress.Loopback, port, logger, handler, fileUploadEnabled: true);
        using var cancellation = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var serverTask = server.RunAsync(cancellation.Token);

        try
        {
            await WaitForPortAsync(port, cancellation.Token).ConfigureAwait(false);
            var body = Encoding.UTF8.GetBytes("hello upload");
            var response = await SendHttpRequestAsync(
                port,
                Encoding.ASCII.GetBytes(
                    "PUT /upload HTTP/1.1\r\n"
                    + "Host: 127.0.0.1\r\n"
                    + "X-Filename: %E4%BD%A0%E5%A5%BD.txt\r\n"
                    + "Content-Type: application/octet-stream\r\n"
                    + $"Content-Length: {body.Length}\r\n"
                    + "\r\n").Concat(body).ToArray(),
                cancellation.Token).ConfigureAwait(false);

            cancellation.Cancel();
            return response.Contains("HTTP/1.1 201 Created", StringComparison.Ordinal)
                && response.Contains("X-Stored-Filename: %E4%BD%A0%E5%A5%BD.txt", StringComparison.OrdinalIgnoreCase)
                && handler.LastRequest is not null
                && handler.LastRequest.SuggestedFileName == "你好.txt"
                && handler.LastRequest.DeclaredLength == body.Length
                && handler.LastBody.SequenceEqual(body)
                && logger.Events.Any(static e => e.Event == "http_request"
                    && Equals(e.Details.GetValueOrDefault("path"), "/upload"));
        }
        finally
        {
            cancellation.Cancel();
            await IgnoreExpectedShutdownAsync(serverTask).ConfigureAwait(false);
        }
    }

    public static async Task<bool> SanitizesExchangeRouteHttpLogsAsync()
    {
        const string token = "AAECAwQFBgcICQoLDA0ODxAREhMUFRYX";
        const string fileId = "AAECAwQFBgcICQoL";
        const string code = "000G40R40M";
        var port = GetFreeTcpPort();
        var logger = new TestStructuredLogger();
        var server = new HttpServer(IPAddress.Loopback, port, logger, new RecordingUploadHandler(), fileUploadEnabled: true);
        using var cancellation = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var serverTask = server.RunAsync(cancellation.Token);

        try
        {
            await WaitForPortAsync(port, cancellation.Token).ConfigureAwait(false);
            var response = await SendHttpRequestAsync(
                port,
                Encoding.ASCII.GetBytes(
                    $"GET /x/{token}/files/{fileId}/known%2Fname.txt?code={code} HTTP/1.1\r\n"
                    + "Host: 127.0.0.1\r\n\r\n"),
                cancellation.Token).ConfigureAwait(false);
            var events = logger.Events;
            var formatted = string.Join('\n', events.Select(JsonLineLogFormatter.Format));
            cancellation.Cancel();

            return response.Contains("HTTP/1.1 404 Not Found", StringComparison.Ordinal)
                && events.Where(static logEvent => logEvent.Event is "http_request" or "http_response")
                    .All(static logEvent => Equals(logEvent.Details.GetValueOrDefault("path"), "/x/{token}/files/{fileId}"))
                && !formatted.Contains(token, StringComparison.Ordinal)
                && !formatted.Contains(fileId, StringComparison.Ordinal)
                && !formatted.Contains(code, StringComparison.Ordinal);
        }
        finally
        {
            cancellation.Cancel();
            await IgnoreExpectedShutdownAsync(serverTask).ConfigureAwait(false);
        }
    }

    public static async Task<bool> StoresBrowserMultipartPostAsync()
    {
        const string boundary = "BrowserUpload";
        var port = GetFreeTcpPort();
        var logger = new TestStructuredLogger();
        var handler = new RecordingMultipartUploadHandler();
        var server = new HttpServer(IPAddress.Loopback, port, logger, handler, fileUploadEnabled: true);
        using var cancellation = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var serverTask = server.RunAsync(cancellation.Token);

        try
        {
            await WaitForPortAsync(port, cancellation.Token).ConfigureAwait(false);
            var body = MultipartBody(
                boundary,
                "Content-Disposition: form-data; name=\"file\"; filename=\"first.txt\"\r\nContent-Type: text/plain\r\n\r\nfirst",
                "Content-Disposition: form-data; name=\"file\"; filename=\"second.txt\"\r\n\r\nsecond");
            var bodyBytes = Encoding.UTF8.GetBytes(body);
            var request = Encoding.ASCII.GetBytes(
                    "POST /upload HTTP/1.1\r\n"
                    + "Host: 127.0.0.1\r\n"
                    + $"Content-Type: multipart/form-data; boundary={boundary}\r\n"
                    + $"Content-Length: {bodyBytes.Length}\r\n\r\n")
                .Concat(bodyBytes)
                .ToArray();
            var response = await SendHttpRequestAsync(port, request, cancellation.Token).ConfigureAwait(false);

            cancellation.Cancel();
            return response.Contains("HTTP/1.1 201 Created", StringComparison.Ordinal)
                && response.Contains("Only the first file was stored", StringComparison.Ordinal)
                && handler.LastRequest?.DeclaredLength == bodyBytes.Length
                && handler.LastResult?.AdditionalFilePartEncountered == true
                && handler.LastResult?.File.SuggestedFileName == "first.txt"
                && Encoding.UTF8.GetString(handler.LastBody) == "first";
        }
        finally
        {
            cancellation.Cancel();
            await IgnoreExpectedShutdownAsync(serverTask).ConfigureAwait(false);
        }
    }

    public static async Task<bool> RejectsMalformedBrowserMultipartPostAsync()
    {
        var response = await SendSingleRequestAsync(
            "POST /upload HTTP/1.1\r\nHost: 127.0.0.1\r\nContent-Type: text/plain\r\nContent-Length: 3\r\n\r\nabc",
            handler: new RecordingMultipartUploadHandler()).ConfigureAwait(false);
        return response.Contains("HTTP/1.1 400 Bad Request", StringComparison.Ordinal)
            && response.Contains("Malformed multipart upload", StringComparison.Ordinal);
    }

    public static async Task<bool> ParsesMultipartFirstFileAcrossReadChunksAsync()
    {
        const string boundary = "AaB03x";
        var body = MultipartBody(boundary,
            "Content-Disposition: form-data; name=\"note\"\r\n\r\nignored",
            "Content-Disposition: form-data; name=\"file\"; filename=\"..\\unsafe.txt\"\r\nContent-Type: text/plain\r\n\r\nabc123",
            "Content-Disposition: form-data; name=\"after\"\r\n\r\nignored-too");
        await using var source = new ChunkedReadStream(Encoding.UTF8.GetBytes(body), chunkSize: 3);
        await using var destination = new MemoryStream();

        var result = await MultipartFormReader.ReadFirstFileAsync(
            source,
            $"multipart/form-data; boundary={boundary}",
            destination,
            maxFileBytes: 16,
            CancellationToken.None).ConfigureAwait(false);

        return result.File.FieldName == "file"
            && result.File.SuggestedFileName == "unsafe.txt"
            && result.File.ContentType == "text/plain"
            && result.File.BytesWritten == 6
            && !result.AdditionalFilePartEncountered
            && result.FinalBoundaryReached
            && Encoding.UTF8.GetString(destination.ToArray()) == "abc123";
    }

    public static async Task<bool> MultipartRejectsMissingFinalBoundaryAsync()
    {
        const string boundary = "MissingEnd";
        var body =
            $"--{boundary}\r\n"
            + "Content-Disposition: form-data; name=\"file\"; filename=\"photo.jpg\"\r\n\r\n"
            + "abc";
        await using var source = new MemoryStream(Encoding.UTF8.GetBytes(body));
        await using var destination = new MemoryStream();

        try
        {
            await MultipartFormReader.ReadFirstFileAsync(
                source,
                $"multipart/form-data; boundary={boundary}",
                destination,
                maxFileBytes: 16,
                CancellationToken.None).ConfigureAwait(false);
            return false;
        }
        catch (MultipartFormParseException ex)
        {
            return ex.Message.Contains("final boundary", StringComparison.OrdinalIgnoreCase);
        }
    }

    public static async Task<bool> MultipartRejectsOversizedHeadersAndNonFileFieldsAsync()
    {
        const string boundary = "Limits";
        var headerBody = MultipartBody(boundary,
            "Content-Disposition: form-data; name=\"file\"; filename=\"a.txt\"\r\nX-Long: 1234567890\r\n\r\nabc");
        var fieldBody = MultipartBody(boundary,
            "Content-Disposition: form-data; name=\"note\"\r\n\r\n12345",
            "Content-Disposition: form-data; name=\"file\"; filename=\"a.txt\"\r\n\r\nabc");

        var headerRejected = await ThrowsMultipartParseAsync(
            headerBody,
            boundary,
            maxPartHeaderBytes: 32,
            maxNonFilePartBytes: MultipartFormReader.DefaultMaxNonFilePartBytes).ConfigureAwait(false);
        var fieldRejected = await ThrowsMultipartParseAsync(
            fieldBody,
            boundary,
            maxPartHeaderBytes: MultipartFormReader.DefaultMaxPartHeaderBytes,
            maxNonFilePartBytes: 4).ConfigureAwait(false);

        return headerRejected && fieldRejected;
    }

    public static async Task<bool> MultipartStopsAtSecondFilePartWithoutReadingItAsync()
    {
        const string boundary = "TwoFiles";
        var body =
            $"--{boundary}\r\n"
            + "Content-Disposition: form-data; name=\"file\"; filename=\"first.txt\"\r\n\r\n"
            + "first\r\n"
            + $"--{boundary}\r\n"
            + "Content-Disposition: form-data; name=\"file\"; filename=\"second.txt\"\r\n\r\n"
            + "second-file-body-without-final-boundary";
        await using var source = new MemoryStream(Encoding.UTF8.GetBytes(body));
        await using var destination = new MemoryStream();

        var result = await MultipartFormReader.ReadFirstFileAsync(
            source,
            $"multipart/form-data; boundary={boundary}",
            destination,
            maxFileBytes: 16,
            CancellationToken.None).ConfigureAwait(false);

        return result.File.SuggestedFileName == "first.txt"
            && result.File.BytesWritten == 5
            && result.AdditionalFilePartEncountered
            && !result.FinalBoundaryReached
            && Encoding.UTF8.GetString(destination.ToArray()) == "first";
    }

    public static async Task<bool> RejectsRawPutWithoutContentLengthAsync()
    {
        var response = await SendSingleRequestAsync("PUT /upload HTTP/1.1\r\nHost: 127.0.0.1\r\n\r\n").ConfigureAwait(false);
        return response.Contains("HTTP/1.1 411 Length Required", StringComparison.Ordinal)
            && response.Contains("This upload needs a Content-Length", StringComparison.Ordinal);
    }

    public static async Task<bool> RejectsConflictingContentLengthAsync()
    {
        var response = await SendSingleRequestAsync(
            "PUT /upload HTTP/1.1\r\nHost: 127.0.0.1\r\nContent-Length: 1\r\nContent-Length: 2\r\n\r\nx").ConfigureAwait(false);
        return response.Contains("HTTP/1.1 400 Bad Request", StringComparison.Ordinal);
    }

    public static async Task<bool> RejectsOversizedRawPutBeforeReadingBodyAsync()
    {
        var port = GetFreeTcpPort();
        var logger = new TestStructuredLogger();
        var handler = new RecordingUploadHandler();
        var server = new HttpServer(IPAddress.Loopback, port, logger, handler, fileUploadEnabled: true, maxUploadBytes: 4);
        using var cancellation = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var serverTask = server.RunAsync(cancellation.Token);

        try
        {
            await WaitForPortAsync(port, cancellation.Token).ConfigureAwait(false);
            var response = await SendHttpRequestAsync(
                port,
                Encoding.ASCII.GetBytes("PUT /upload HTTP/1.1\r\nHost: 127.0.0.1\r\nContent-Length: 5\r\n\r\n12345"),
                cancellation.Token).ConfigureAwait(false);
            cancellation.Cancel();

            return response.Contains("HTTP/1.1 413 Payload Too Large", StringComparison.Ordinal)
                && handler.LastRequest is null;
        }
        finally
        {
            cancellation.Cancel();
            await IgnoreExpectedShutdownAsync(serverTask).ConfigureAwait(false);
        }
    }

    public static async Task<bool> RejectsUploadWhenDisabledAsync()
    {
        var response = await SendSingleRequestAsync("PUT /upload HTTP/1.1\r\nHost: 127.0.0.1\r\nContent-Length: 0\r\n\r\n", fileUploadEnabled: false)
            .ConfigureAwait(false);
        return response.Contains("HTTP/1.1 403 Forbidden", StringComparison.Ordinal)
            && response.Contains("File upload is turned off", StringComparison.Ordinal);
    }

    public static async Task<bool> MapsUploadHandlerRejectionsAsync()
    {
        var insufficient = await SendSingleRequestAsync(
            "PUT /upload HTTP/1.1\r\nHost: 127.0.0.1\r\nContent-Length: 0\r\n\r\n",
            handler: new RejectingUploadHandler(UploadRejectCode.InsufficientStorage)).ConfigureAwait(false);
        var busy = await SendSingleRequestAsync(
            "PUT /upload HTTP/1.1\r\nHost: 127.0.0.1\r\nContent-Length: 0\r\n\r\n",
            handler: new RejectingUploadHandler(UploadRejectCode.Busy)).ConfigureAwait(false);
        return insufficient.Contains("HTTP/1.1 507 Insufficient Storage", StringComparison.Ordinal)
            && busy.Contains("HTTP/1.1 503 Service Unavailable", StringComparison.Ordinal);
    }

    public static async Task<bool> ServesStatusJsonWithoutPrivateAddressesAsync()
    {
        var provider = new FakeStatusProvider(
            new LocalWebStatusSnapshot(
                Running: true,
                Faulted: false,
                FaultCategory: null,
                ReceiverName: "Living Room",
                SenderConnected: true,
                NowPlaying: new LocalWebNowPlayingSnapshot("Song", "Artist", "Album", 120, 30, HasArtwork: true),
                Volume: new LocalWebVolumeSnapshot(-12.5, false),
                Upload: new LocalWebUploadSnapshot(Enabled: true, MaxBytes: 4096),
                PipelineMetrics: new PipelineMetricsSnapshot(
                    DateTimeOffset.UnixEpoch,
                    PacketsReceived: 42,
                    PacketsLost: 2,
                    JitterMilliseconds: 1.25,
                    BufferOccupancyFrames: 6174,
                    DecodeErrors: 3,
                    Underruns: 4)),
            null);
        var response = await SendSingleRequestAsync(
            "GET /api/status HTTP/1.1\r\nHost: 127.0.0.1\r\n\r\n",
            statusPageEnabled: true,
            statusProvider: provider).ConfigureAwait(false);

        return response.Contains("HTTP/1.1 200 OK", StringComparison.Ordinal)
            && response.Contains("Content-Type: application/json", StringComparison.OrdinalIgnoreCase)
            && response.Contains("\"receiverName\":\"Living Room\"", StringComparison.Ordinal)
            && response.Contains("\"senderConnected\":true", StringComparison.Ordinal)
            && response.Contains("\"hasArtwork\":true", StringComparison.Ordinal)
            && response.Contains("\"maxBytes\":4096", StringComparison.Ordinal)
            && response.Contains("\"packetsReceived\":42", StringComparison.Ordinal)
            && response.Contains("\"packetsLost\":2", StringComparison.Ordinal)
            && response.Contains("\"bufferOccupancyFrames\":6174", StringComparison.Ordinal)
            && !response.Contains("remoteIp", StringComparison.OrdinalIgnoreCase)
            && !response.Contains("localAddress", StringComparison.OrdinalIgnoreCase)
            && !response.Contains("192.168.", StringComparison.Ordinal)
            && !response.Contains("raw exception", StringComparison.OrdinalIgnoreCase);
    }

    public static async Task<bool> RejectsStatusApiWhenDisabledAsync()
    {
        var response = await SendSingleRequestAsync("GET /api/status HTTP/1.1\r\nHost: 127.0.0.1\r\n\r\n", statusPageEnabled: false)
            .ConfigureAwait(false);
        return response.Contains("HTTP/1.1 403 Forbidden", StringComparison.Ordinal)
            && response.Contains("Status page is turned off", StringComparison.Ordinal);
    }

    public static async Task<bool> ServesArtworkWithEtagAsync()
    {
        byte[] artwork = [0x01, 0x02, 0x03, 0x04];
        var etag = "\"" + Convert.ToHexString(SHA256.HashData(artwork)).ToLowerInvariant() + "\"";
        var provider = new FakeStatusProvider(
            CreateDefaultStatusSnapshot(hasArtwork: true),
            new LocalWebArtworkSnapshot(artwork, "image/png"));
        var first = await SendSingleRequestAsync(
            "GET /api/artwork HTTP/1.1\r\nHost: 127.0.0.1\r\n\r\n",
            statusPageEnabled: true,
            statusProvider: provider).ConfigureAwait(false);
        var second = await SendSingleRequestAsync(
            $"GET /api/artwork HTTP/1.1\r\nHost: 127.0.0.1\r\nIf-None-Match: {etag}\r\n\r\n",
            statusPageEnabled: true,
            statusProvider: provider).ConfigureAwait(false);

        return first.Contains("HTTP/1.1 200 OK", StringComparison.Ordinal)
            && first.Contains("Content-Type: image/png", StringComparison.OrdinalIgnoreCase)
            && first.Contains($"ETag: {etag}", StringComparison.Ordinal)
            && second.Contains("HTTP/1.1 304 Not Modified", StringComparison.Ordinal)
            && second.Contains($"ETag: {etag}", StringComparison.Ordinal);
    }

    public static async Task<bool> ServesUploadOnlyPageWhenStatusDisabledAsync()
    {
        var response = await SendSingleRequestAsync(
            "GET / HTTP/1.1\r\nHost: 127.0.0.1\r\n\r\n",
            fileUploadEnabled: true,
            statusPageEnabled: false,
            statusProvider: new FakeStatusProvider(CreateDefaultStatusSnapshot(), null)).ConfigureAwait(false);
        return response.Contains("HTTP/1.1 200 OK", StringComparison.Ordinal)
            && response.Contains("Content-Type: text/html", StringComparison.OrdinalIgnoreCase)
            && response.Contains("Files are saved on this PC (Windows AirPlay). Max 4 KB.", StringComparison.Ordinal)
            && response.Contains("Status page is turned off on this receiver.", StringComparison.Ordinal);
    }

    public static async Task<bool> RejectsRootWhenAllLocalWebFeaturesDisabledAsync()
    {
        var response = await SendSingleRequestAsync(
            "GET / HTTP/1.1\r\nHost: 127.0.0.1\r\n\r\n",
            fileUploadEnabled: false,
            statusPageEnabled: false).ConfigureAwait(false);
        return response.Contains("HTTP/1.1 403 Forbidden", StringComparison.Ordinal)
            && response.Contains("Local web features are turned off", StringComparison.Ordinal);
    }

    public static async Task<bool> ClosesOverflowConnectionWhenHttpCapIsExceededAsync()
    {
        var port = GetFreeTcpPort();
        var logger = new TestStructuredLogger();
        var server = new HttpServer(IPAddress.Loopback, port, logger, new RecordingUploadHandler(), fileUploadEnabled: true, maxConcurrentClients: 1);
        using var cancellation = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var serverTask = server.RunAsync(cancellation.Token);

        try
        {
            using var firstClient = await ConnectWhenReadyAsync(port, cancellation.Token).ConfigureAwait(false);

            using var overflowClient = new TcpClient();
            await overflowClient.ConnectAsync(IPAddress.Loopback, port, cancellation.Token).ConfigureAwait(false);
            var overflowClosed = await IsClosedByServerAsync(overflowClient, cancellation.Token).ConfigureAwait(false);
            var logged = await WaitForLogEventAsync(
                logger,
                static e => e.Event == "http_connection_cap_exceeded"
                    && Equals(e.Details.GetValueOrDefault("maxConcurrentClients"), 1),
                cancellation.Token).ConfigureAwait(false);

            cancellation.Cancel();
            return overflowClosed && logged;
        }
        finally
        {
            cancellation.Cancel();
            await IgnoreExpectedShutdownAsync(serverTask).ConfigureAwait(false);
        }
    }

    private static async Task<string> SendSingleRequestAsync(
        string request,
        bool fileUploadEnabled = true,
        IUploadHandler? handler = null,
        bool statusPageEnabled = false,
        ILocalWebStatusProvider? statusProvider = null)
    {
        var port = GetFreeTcpPort();
        var logger = new TestStructuredLogger();
        var server = new HttpServer(
            IPAddress.Loopback,
            port,
            logger,
            handler ?? new RecordingUploadHandler(),
            fileUploadEnabled,
            statusProvider: statusProvider,
            statusPageEnabled: statusPageEnabled);
        using var cancellation = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var serverTask = server.RunAsync(cancellation.Token);

        try
        {
            await WaitForPortAsync(port, cancellation.Token).ConfigureAwait(false);
            var response = await SendHttpRequestAsync(port, Encoding.ASCII.GetBytes(request), cancellation.Token).ConfigureAwait(false);
            cancellation.Cancel();
            return response;
        }
        finally
        {
            cancellation.Cancel();
            await IgnoreExpectedShutdownAsync(serverTask).ConfigureAwait(false);
        }
    }

    private static int GetFreeTcpPort()
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        listener.Stop();
        return port;
    }

    private static async Task<TcpClient> ConnectWhenReadyAsync(int port, CancellationToken cancellationToken)
    {
        for (var i = 0; i < 50; i++)
        {
            var client = new TcpClient();
            try
            {
                await client.ConnectAsync(IPAddress.Loopback, port, cancellationToken).ConfigureAwait(false);
                return client;
            }
            catch (SocketException)
            {
                client.Dispose();
                await Task.Delay(50, cancellationToken).ConfigureAwait(false);
            }
            catch
            {
                client.Dispose();
                throw;
            }
        }

        throw new TimeoutException("HTTP test server did not start listening.");
    }

    private static async Task<bool> WaitForLogEventAsync(
        TestStructuredLogger logger,
        Func<WinAirReceiver.Diagnostics.StructuredLogEvent, bool> predicate,
        CancellationToken cancellationToken)
    {
        while (!cancellationToken.IsCancellationRequested)
        {
            if (logger.Events.Any(predicate))
            {
                return true;
            }

            await Task.Delay(25, cancellationToken).ConfigureAwait(false);
        }

        return false;
    }

    private static async Task WaitForPortAsync(int port, CancellationToken cancellationToken)
    {
        for (var i = 0; i < 50; i++)
        {
            try
            {
                using var client = new TcpClient();
                await client.ConnectAsync(IPAddress.Loopback, port, cancellationToken).ConfigureAwait(false);
                return;
            }
            catch (SocketException)
            {
                await Task.Delay(50, cancellationToken).ConfigureAwait(false);
            }
        }

        throw new TimeoutException("HTTP test server did not start listening.");
    }

    private static async Task<string> SendHttpRequestAsync(int port, byte[] requestBytes, CancellationToken cancellationToken)
    {
        using var client = new TcpClient();
        await client.ConnectAsync(IPAddress.Loopback, port, cancellationToken).ConfigureAwait(false);
        await using var stream = client.GetStream();
        await stream.WriteAsync(requestBytes, cancellationToken).ConfigureAwait(false);
        await stream.FlushAsync(cancellationToken).ConfigureAwait(false);

        using var response = new MemoryStream();
        var buffer = new byte[4096];
        while (true)
        {
            var read = await stream.ReadAsync(buffer, cancellationToken).ConfigureAwait(false);
            if (read == 0)
            {
                break;
            }

            response.Write(buffer, 0, read);
        }

        return Encoding.UTF8.GetString(response.ToArray());
    }

    private static async Task<bool> IsClosedByServerAsync(TcpClient client, CancellationToken cancellationToken)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(2));
        var buffer = new byte[1];
        try
        {
            var read = await client.GetStream().ReadAsync(buffer, timeout.Token).ConfigureAwait(false);
            return read == 0;
        }
        catch (Exception ex) when (ex is IOException or SocketException)
        {
            return true;
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return false;
        }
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

    private sealed class RecordingUploadHandler : IUploadHandler
    {
        public UploadRequest? LastRequest { get; private set; }

        public byte[] LastBody { get; private set; } = [];

        public async Task<UploadOutcome> HandleUploadAsync(
            UploadRequest request,
            Stream content,
            CancellationToken cancellationToken)
        {
            LastRequest = request;
            using var target = new MemoryStream();
            await content.CopyToAsync(target, cancellationToken).ConfigureAwait(false);
            LastBody = target.ToArray();
            return UploadOutcome.Stored(request.SuggestedFileName, LastBody.Length);
        }
    }

    private sealed class RecordingMultipartUploadHandler : IUploadHandler, IMultipartUploadHandler
    {
        public MultipartUploadRequest? LastRequest { get; private set; }

        public MultipartFormReadResult? LastResult { get; private set; }

        public byte[] LastBody { get; private set; } = [];

        public Task<UploadOutcome> HandleUploadAsync(
            UploadRequest request,
            Stream content,
            CancellationToken cancellationToken)
        {
            return Task.FromResult(UploadOutcome.Rejected(UploadRejectCode.BadRequest, "Raw upload was not expected."));
        }

        public async Task<UploadOutcome> HandleMultipartUploadAsync(
            MultipartUploadRequest request,
            MultipartUploadContentReader contentReader,
            CancellationToken cancellationToken)
        {
            LastRequest = request;
            using var target = new MemoryStream();
            var result = await contentReader(target, cancellationToken).ConfigureAwait(false);
            LastResult = result;
            LastBody = target.ToArray();
            return UploadOutcome.Stored(result.File.SuggestedFileName, result.File.BytesWritten) with
            {
                AdditionalFilePartsIgnored = result.AdditionalFilePartEncountered
            };
        }
    }

    private sealed class RejectingUploadHandler(UploadRejectCode code) : IUploadHandler
    {
        public Task<UploadOutcome> HandleUploadAsync(
            UploadRequest request,
            Stream content,
            CancellationToken cancellationToken)
        {
            return Task.FromResult(UploadOutcome.Rejected(code, code.ToString()));
        }
    }

    private sealed class FakeStatusProvider(LocalWebStatusSnapshot snapshot, LocalWebArtworkSnapshot? artwork) : ILocalWebStatusProvider
    {
        public LocalWebStatusSnapshot GetStatusSnapshot() => snapshot;

        public LocalWebArtworkSnapshot? GetArtworkSnapshot() => artwork;
    }

    private static LocalWebStatusSnapshot CreateDefaultStatusSnapshot(bool hasArtwork = false)
    {
        return new LocalWebStatusSnapshot(
            Running: true,
            Faulted: false,
            FaultCategory: null,
            ReceiverName: "Windows AirPlay",
            SenderConnected: false,
            NowPlaying: new LocalWebNowPlayingSnapshot(null, null, null, null, null, hasArtwork),
            Volume: new LocalWebVolumeSnapshot(null, null),
            Upload: new LocalWebUploadSnapshot(Enabled: true, MaxBytes: 4096));
    }

    private static async Task<bool> ThrowsMultipartParseAsync(
        string body,
        string boundary,
        int maxPartHeaderBytes,
        long maxNonFilePartBytes)
    {
        await using var source = new MemoryStream(Encoding.UTF8.GetBytes(body));
        await using var destination = new MemoryStream();
        try
        {
            await MultipartFormReader.ReadFirstFileAsync(
                source,
                $"multipart/form-data; boundary={boundary}",
                destination,
                maxFileBytes: 16,
                CancellationToken.None,
                maxPartHeaderBytes,
                maxNonFilePartBytes).ConfigureAwait(false);
            return false;
        }
        catch (MultipartFormParseException)
        {
            return true;
        }
    }

    private static string MultipartBody(string boundary, params string[] parts)
    {
        var builder = new StringBuilder();
        foreach (var part in parts)
        {
            builder.Append("--");
            builder.Append(boundary);
            builder.Append("\r\n");
            builder.Append(part);
            builder.Append("\r\n");
        }

        builder.Append("--");
        builder.Append(boundary);
        builder.Append("--\r\n");
        return builder.ToString();
    }

    private sealed class ChunkedReadStream(byte[] data, int chunkSize) : Stream
    {
        private int offset;

        public override bool CanRead => true;

        public override bool CanSeek => false;

        public override bool CanWrite => false;

        public override long Length => data.Length;

        public override long Position
        {
            get => offset;
            set => throw new NotSupportedException();
        }

        public override void Flush()
        {
        }

        public override int Read(byte[] buffer, int offset, int count)
        {
            return ReadAsync(buffer.AsMemory(offset, count)).AsTask().GetAwaiter().GetResult();
        }

        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            if (offset >= data.Length)
            {
                return ValueTask.FromResult(0);
            }

            var count = Math.Min(Math.Min(buffer.Length, chunkSize), data.Length - offset);
            data.AsMemory(offset, count).CopyTo(buffer);
            offset += count;
            return ValueTask.FromResult(count);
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
}
