// SPDX-License-Identifier: GPL-3.0-or-later

using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using WinAirReceiver.Diagnostics;

namespace WinAirReceiver.Http;

public sealed class HttpServer
{
    public const int DefaultMaxConcurrentClients = 16;
    public const long DefaultMaxUploadBytes = 4L * 1024 * 1024 * 1024;
    public const long MaxUploadBytesCeiling = 64L * 1024 * 1024 * 1024;

    private readonly IPAddress localAddress;
    private readonly int port;
    private readonly IStructuredLogger logger;
    private readonly IUploadHandler uploadHandler;
    private readonly bool fileUploadEnabled;
    private readonly bool statusPageEnabled;
    private readonly ILocalWebStatusProvider? statusProvider;
    private readonly long maxUploadBytes;
    private readonly int maxConcurrentClients;

    public HttpServer(
        IPAddress localAddress,
        int port,
        IStructuredLogger logger,
        IUploadHandler uploadHandler,
        bool fileUploadEnabled,
        long maxUploadBytes = DefaultMaxUploadBytes,
        int maxConcurrentClients = DefaultMaxConcurrentClients,
        ILocalWebStatusProvider? statusProvider = null,
        bool statusPageEnabled = false)
    {
        if (port is <= 0 or > 65535)
        {
            throw new ArgumentOutOfRangeException(nameof(port), "HTTP port must be in the 1-65535 range.");
        }

        if (maxUploadBytes <= 0 || maxUploadBytes > MaxUploadBytesCeiling)
        {
            throw new ArgumentOutOfRangeException(nameof(maxUploadBytes), "HTTP upload size limit must be between 1 byte and 64 GB.");
        }

        if (maxConcurrentClients <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(maxConcurrentClients), "HTTP concurrent client cap must be positive.");
        }

        this.localAddress = localAddress;
        this.port = port;
        this.logger = logger;
        this.uploadHandler = uploadHandler;
        this.fileUploadEnabled = fileUploadEnabled;
        this.statusPageEnabled = statusPageEnabled;
        this.statusProvider = statusProvider;
        this.maxUploadBytes = maxUploadBytes;
        this.maxConcurrentClients = maxConcurrentClients;
    }

    public async Task RunAsync(CancellationToken cancellationToken)
    {
        var listener = new TcpListener(localAddress, port);
        listener.Server.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, true);
        listener.Start();

        logger.Log("information", LogStages.Http, "http_listener_started", new Dictionary<string, object?>
        {
            ["address"] = localAddress.ToString(),
            ["addressFamily"] = localAddress.AddressFamily.ToString(),
            ["port"] = port,
            ["fileUploadEnabled"] = fileUploadEnabled,
            ["statusPageEnabled"] = statusPageEnabled,
            ["maxUploadBytes"] = maxUploadBytes,
            ["maxConcurrentClients"] = maxConcurrentClients
        });

        using var connectionSlots = new SemaphoreSlim(maxConcurrentClients, maxConcurrentClients);
        try
        {
            while (!cancellationToken.IsCancellationRequested)
            {
                TcpClient client;
                try
                {
                    client = await listener.AcceptTcpClientAsync(cancellationToken).ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                    break;
                }

                if (!connectionSlots.Wait(0))
                {
                    logger.Log("warning", LogStages.Http, "http_connection_cap_exceeded", new Dictionary<string, object?>
                    {
                        ["maxConcurrentClients"] = maxConcurrentClients
                    }, remoteIp: (client.Client.RemoteEndPoint as IPEndPoint)?.Address.ToString());
                    client.Dispose();
                    continue;
                }

                _ = Task.Run(async () =>
                {
                    try
                    {
                        await HandleClientAsync(client, cancellationToken).ConfigureAwait(false);
                    }
                    finally
                    {
                        connectionSlots.Release();
                    }
                }, CancellationToken.None);
            }
        }
        finally
        {
            listener.Stop();
        }
    }

    private async Task HandleClientAsync(TcpClient client, CancellationToken cancellationToken)
    {
        var remoteIp = (client.Client.RemoteEndPoint as IPEndPoint)?.Address.ToString();
        using (client)
        using (var stream = client.GetStream())
        {
            HttpRequest? request;
            try
            {
                request = await HttpMessageReader.ReadAsync(stream, cancellationToken).ConfigureAwait(false);
                if (request is null)
                {
                    return;
                }
            }
            catch (Exception ex) when (ex is IOException or HttpParseException or SocketException)
            {
                logger.Log("warning", LogStages.Http, "http_read_failed", new Dictionary<string, object?>
                {
                    ["message"] = ex.Message
                }, remoteIp: remoteIp);
                await WriteResponseAsync(stream, HttpResponse.Text(400, "Bad Request", "Malformed HTTP request."), cancellationToken)
                    .ConfigureAwait(false);
                return;
            }

            logger.Log("information", LogStages.Http, "http_request", new Dictionary<string, object?>
            {
                ["method"] = request.Method,
                ["path"] = request.Path,
                ["headerNames"] = request.Headers.Keys.OrderBy(static name => name, StringComparer.OrdinalIgnoreCase).ToArray(),
                ["hasContentLength"] = request.GetHeaderValues("Content-Length").Count > 0,
                ["hasTransferEncoding"] = request.GetHeaderValues("Transfer-Encoding").Count > 0,
                ["hasFilenameHeader"] = request.GetHeaderValues("X-Filename").Count > 0,
                ["contentType"] = request.GetHeader("Content-Type")
            }, remoteIp: remoteIp);

            HttpResponse response;
            try
            {
                response = await HandleRequestAsync(request, stream, remoteIp, cancellationToken).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.Log("warning", LogStages.Http, "http_request_failed", new Dictionary<string, object?>
                {
                    ["method"] = request.Method,
                    ["path"] = request.Path,
                    ["exceptionType"] = ex.GetType().FullName
                }, remoteIp: remoteIp);
                response = HttpResponse.Text(500, "Internal Server Error", "The receiver could not handle this request.");
            }

            await WriteResponseAsync(stream, response, cancellationToken).ConfigureAwait(false);
            logger.Log("information", LogStages.Http, "http_response", new Dictionary<string, object?>
            {
                ["method"] = request.Method,
                ["path"] = request.Path,
                ["status"] = response.StatusCode,
                ["reason"] = response.ReasonPhrase
            }, remoteIp: remoteIp);
        }
    }

    private async Task<HttpResponse> HandleRequestAsync(
        HttpRequest request,
        Stream stream,
        string? remoteIp,
        CancellationToken cancellationToken)
    {
        if (string.Equals(request.Path, "/", StringComparison.OrdinalIgnoreCase))
        {
            return HandlePageRequest(request);
        }

        if (string.Equals(request.Path, "/api/status", StringComparison.OrdinalIgnoreCase))
        {
            return HandleStatusRequest(request);
        }

        if (string.Equals(request.Path, "/api/artwork", StringComparison.OrdinalIgnoreCase))
        {
            return HandleArtworkRequest(request);
        }

        if (string.Equals(request.Path, "/upload", StringComparison.OrdinalIgnoreCase))
        {
            return await HandleUploadRequestAsync(request, stream, remoteIp, cancellationToken).ConfigureAwait(false);
        }

        return HttpResponse.Text(404, "Not Found", "Not found.");
    }

    private HttpResponse HandlePageRequest(HttpRequest request)
    {
        if (!string.Equals(request.Method, "GET", StringComparison.OrdinalIgnoreCase))
        {
            return HttpResponse.Text(405, "Method Not Allowed", "Method not allowed.", new Dictionary<string, string>
            {
                ["Allow"] = "GET"
            });
        }

        if (!statusPageEnabled && !fileUploadEnabled)
        {
            return HttpResponse.Text(403, "Forbidden", "Local web features are turned off on this receiver.");
        }

        var snapshot = GetStatusSnapshot();
        return HttpResponse.Html(200, "OK", LocalWebPageRenderer.Render(snapshot, statusPageEnabled, fileUploadEnabled), new Dictionary<string, string>
        {
            ["Cache-Control"] = "no-cache",
            ["Content-Security-Policy"] = "default-src 'self'; img-src 'self' data:; style-src 'unsafe-inline'; script-src 'unsafe-inline'; connect-src 'self'; base-uri 'none'; frame-ancestors 'none'"
        });
    }

    private HttpResponse HandleStatusRequest(HttpRequest request)
    {
        if (!string.Equals(request.Method, "GET", StringComparison.OrdinalIgnoreCase))
        {
            return HttpResponse.Text(405, "Method Not Allowed", "Method not allowed.", new Dictionary<string, string>
            {
                ["Allow"] = "GET"
            });
        }

        if (!statusPageEnabled)
        {
            return HttpResponse.Text(403, "Forbidden", "Status page is turned off on this receiver.");
        }

        return HttpResponse.Json(200, "OK", GetStatusSnapshot(), new Dictionary<string, string>
        {
            ["Cache-Control"] = "no-store"
        });
    }

    private HttpResponse HandleArtworkRequest(HttpRequest request)
    {
        if (!string.Equals(request.Method, "GET", StringComparison.OrdinalIgnoreCase))
        {
            return HttpResponse.Text(405, "Method Not Allowed", "Method not allowed.", new Dictionary<string, string>
            {
                ["Allow"] = "GET"
            });
        }

        if (!statusPageEnabled)
        {
            return HttpResponse.Text(403, "Forbidden", "Status page is turned off on this receiver.");
        }

        var artwork = statusProvider?.GetArtworkSnapshot();
        if (artwork is null || artwork.Bytes.Length == 0)
        {
            return HttpResponse.Text(404, "Not Found", "No artwork is available.", new Dictionary<string, string>
            {
                ["Cache-Control"] = "no-cache"
            });
        }

        var etag = "\"" + Convert.ToHexString(SHA256.HashData(artwork.Bytes)).ToLowerInvariant() + "\"";
        var headers = new Dictionary<string, string>
        {
            ["Cache-Control"] = "no-cache",
            ["ETag"] = etag
        };
        if (RequestMatchesEtag(request, etag))
        {
            return HttpResponse.Empty(304, "Not Modified", headers);
        }

        var contentType = string.IsNullOrWhiteSpace(artwork.ContentType)
            ? "application/octet-stream"
            : artwork.ContentType;
        return HttpResponse.Bytes(200, "OK", contentType, artwork.Bytes, headers);
    }

    private async Task<HttpResponse> HandleUploadRequestAsync(
        HttpRequest request,
        Stream stream,
        string? remoteIp,
        CancellationToken cancellationToken)
    {
        if (!fileUploadEnabled)
        {
            return HttpResponse.Text(403, "Forbidden", "File upload is turned off on this receiver.");
        }

        if (string.Equals(request.Method, "PUT", StringComparison.OrdinalIgnoreCase))
        {
            return await HandleRawUploadRequestAsync(request, stream, remoteIp, cancellationToken).ConfigureAwait(false);
        }

        if (string.Equals(request.Method, "POST", StringComparison.OrdinalIgnoreCase))
        {
            return await HandleMultipartUploadRequestAsync(request, stream, remoteIp, cancellationToken).ConfigureAwait(false);
        }

        return HttpResponse.Text(405, "Method Not Allowed", "Method not allowed.", new Dictionary<string, string>
        {
            ["Allow"] = "PUT, POST"
        });
    }

    private async Task<HttpResponse> HandleRawUploadRequestAsync(
        HttpRequest request,
        Stream stream,
        string? remoteIp,
        CancellationToken cancellationToken)
    {
        if (request.GetHeaderValues("Transfer-Encoding").Count > 0)
        {
            return HttpResponse.Text(400, "Bad Request", "Unsupported Transfer-Encoding.");
        }

        if (!TryReadContentLength(request, out var contentLength, out var contentLengthError))
        {
            return string.Equals(contentLengthError, "missing", StringComparison.Ordinal)
                ? HttpResponse.Text(411, "Length Required", "This upload needs a Content-Length. Use the share shortcut or the upload page.")
                : HttpResponse.Text(400, "Bad Request", "Malformed Content-Length.");
        }

        if (contentLength > maxUploadBytes)
        {
            return HttpResponse.Text(
                413,
                "Payload Too Large",
                $"This file is larger than the receiver's upload limit ({FormatBytes(maxUploadBytes)}).");
        }

        var suggestedFileName = FileNameSanitizer.SanitizeOrGenerate(ReadSuggestedFileName(request));
        var contentType = request.GetHeader("Content-Type");
        var body = new HttpBodyStream(stream, request.BodyPrefix, contentLength);
        UploadOutcome outcome;
        try
        {
            outcome = await uploadHandler.HandleUploadAsync(
                new UploadRequest(suggestedFileName, contentType, contentLength, remoteIp),
                body,
                cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException or ArgumentException)
        {
            logger.Log("warning", LogStages.FileReceive, "upload_handler_failed", new Dictionary<string, object?>
            {
                ["exceptionType"] = ex.GetType().FullName,
                ["declaredLength"] = contentLength
            }, remoteIp: remoteIp);
            outcome = UploadOutcome.Rejected(UploadRejectCode.StorageUnavailable, "The receiver could not store the uploaded file.");
        }

        return StoredOrRejectedResponse(outcome, suggestedFileName);
    }

    private async Task<HttpResponse> HandleMultipartUploadRequestAsync(
        HttpRequest request,
        Stream stream,
        string? remoteIp,
        CancellationToken cancellationToken)
    {
        if (request.GetHeaderValues("Transfer-Encoding").Count > 0)
        {
            return HttpResponse.Text(400, "Bad Request", "Unsupported Transfer-Encoding.");
        }

        if (!TryReadContentLength(request, out var contentLength, out var contentLengthError))
        {
            return string.Equals(contentLengthError, "missing", StringComparison.Ordinal)
                ? HttpResponse.Text(411, "Length Required", "This upload needs a Content-Length. Use the browser upload page.")
                : HttpResponse.Text(400, "Bad Request", "Malformed Content-Length.");
        }

        if (contentLength > maxUploadBytes)
        {
            return HttpResponse.Text(
                413,
                "Payload Too Large",
                $"This file is larger than the receiver's upload limit ({FormatBytes(maxUploadBytes)}).");
        }

        var contentTypes = request.GetHeaderValues("Content-Type");
        if (contentTypes.Count != 1 || string.IsNullOrWhiteSpace(contentTypes[0]))
        {
            return HttpResponse.Text(400, "Bad Request", "Multipart upload needs one Content-Type header.");
        }

        if (uploadHandler is not IMultipartUploadHandler multipartUploadHandler)
        {
            return HttpResponse.Text(501, "Not Implemented", "Browser uploads are unavailable on this receiver.");
        }

        var contentType = contentTypes[0];
        var body = new HttpBodyStream(stream, request.BodyPrefix, contentLength);
        UploadOutcome outcome;
        try
        {
            outcome = await multipartUploadHandler.HandleMultipartUploadAsync(
                new MultipartUploadRequest(contentType, contentLength, remoteIp),
                (destination, token) => MultipartFormReader.ReadFirstFileAsync(
                    body,
                    contentType,
                    destination,
                    maxUploadBytes,
                    token),
                cancellationToken).ConfigureAwait(false);
        }
        catch (MultipartFormParseException)
        {
            outcome = UploadOutcome.Rejected(UploadRejectCode.BadRequest, "Malformed multipart upload.");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException or ArgumentException)
        {
            logger.Log("warning", LogStages.FileReceive, "multipart_upload_handler_failed", new Dictionary<string, object?>
            {
                ["exceptionType"] = ex.GetType().FullName,
                ["declaredLength"] = contentLength
            }, remoteIp: remoteIp);
            outcome = UploadOutcome.Rejected(UploadRejectCode.StorageUnavailable, "The receiver could not store the uploaded file.");
        }

        return StoredOrRejectedResponse(outcome, "upload.bin");
    }

    private LocalWebStatusSnapshot GetStatusSnapshot()
    {
        return statusProvider?.GetStatusSnapshot()
            ?? new LocalWebStatusSnapshot(
                Running: false,
                Faulted: false,
                FaultCategory: null,
                ReceiverName: "WinAirReceiver",
                SenderConnected: false,
                NowPlaying: new LocalWebNowPlayingSnapshot(null, null, null, null, null, HasArtwork: false),
                Volume: new LocalWebVolumeSnapshot(null, null),
                Upload: new LocalWebUploadSnapshot(fileUploadEnabled, maxUploadBytes));
    }

    private static bool RequestMatchesEtag(HttpRequest request, string etag)
    {
        return request.GetHeaderValues("If-None-Match")
            .SelectMany(static value => value.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
            .Any(value => string.Equals(value, etag, StringComparison.Ordinal)
                || string.Equals(value, "*", StringComparison.Ordinal));
    }

    private static bool TryReadContentLength(HttpRequest request, out long contentLength, out string? error)
    {
        contentLength = 0;
        error = null;
        var values = request.GetHeaderValues("Content-Length");
        if (values.Count == 0)
        {
            error = "missing";
            return false;
        }

        if (values.Count != 1
            || !long.TryParse(values[0], NumberStyles.None, CultureInfo.InvariantCulture, out contentLength)
            || contentLength < 0)
        {
            error = "malformed";
            return false;
        }

        return true;
    }

    private static string? ReadSuggestedFileName(HttpRequest request)
    {
        var header = request.GetHeader("X-Filename");
        if (!string.IsNullOrWhiteSpace(header))
        {
            return PercentDecode(header);
        }

        foreach (var part in request.Query.Split('&', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var equals = part.IndexOf('=');
            var name = equals < 0 ? part : part[..equals];
            if (!string.Equals(PercentDecode(name), "filename", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            return PercentDecode(equals < 0 ? string.Empty : part[(equals + 1)..]);
        }

        return null;
    }

    private static string PercentDecode(string value)
    {
        try
        {
            return Uri.UnescapeDataString(value.Replace("+", "%20", StringComparison.Ordinal));
        }
        catch (UriFormatException)
        {
            return value;
        }
    }

    private static HttpResponse RejectResponse(UploadOutcome outcome)
    {
        return outcome.RejectCode switch
        {
            UploadRejectCode.BadRequest => HttpResponse.Text(400, "Bad Request", outcome.RejectReason ?? "Bad upload request."),
            UploadRejectCode.Conflict => HttpResponse.Text(409, "Conflict", outcome.RejectReason ?? "The receiver could not choose a safe destination filename."),
            UploadRejectCode.Busy => HttpResponse.Text(503, "Service Unavailable", "The receiver is busy with other uploads. Try again in a moment."),
            UploadRejectCode.InsufficientStorage => HttpResponse.Text(507, "Insufficient Storage", "Not enough free space on the receiving PC."),
            UploadRejectCode.StorageUnavailable => HttpResponse.Text(503, "Service Unavailable", outcome.RejectReason ?? "The receiver could not store the uploaded file."),
            _ => HttpResponse.Text(500, "Internal Server Error", "The receiver could not store the uploaded file.")
        };
    }

    private static HttpResponse StoredOrRejectedResponse(UploadOutcome outcome, string fallbackFileName)
    {
        if (!outcome.Accepted)
        {
            return RejectResponse(outcome);
        }

        var storedFileName = outcome.StoredAsFileName ?? fallbackFileName;
        var message = outcome.AdditionalFilePartsIgnored
            ? $"Stored as {storedFileName}. Only the first file was stored."
            : $"Stored as {storedFileName}.";
        return HttpResponse.Text(201, "Created", message, new Dictionary<string, string>
        {
            ["X-Stored-Filename"] = Uri.EscapeDataString(storedFileName)
        });
    }

    private static async Task WriteResponseAsync(Stream stream, HttpResponse response, CancellationToken cancellationToken)
    {
        var headers = new Dictionary<string, string>(response.Headers, StringComparer.OrdinalIgnoreCase)
        {
            ["Content-Length"] = response.Body.Length.ToString(CultureInfo.InvariantCulture),
            ["Connection"] = "close",
            ["Server"] = "WinAirReceiver"
        };
        var headerText = new StringBuilder();
        headerText.Append(CultureInfo.InvariantCulture, $"HTTP/1.1 {response.StatusCode} {response.ReasonPhrase}\r\n");
        foreach (var header in headers)
        {
            headerText.Append(header.Key);
            headerText.Append(": ");
            headerText.Append(header.Value);
            headerText.Append("\r\n");
        }

        headerText.Append("\r\n");
        var headerBytes = Encoding.ASCII.GetBytes(headerText.ToString());
        await stream.WriteAsync(headerBytes, cancellationToken).ConfigureAwait(false);
        if (response.Body.Length > 0)
        {
            await stream.WriteAsync(response.Body, cancellationToken).ConfigureAwait(false);
        }

        await stream.FlushAsync(cancellationToken).ConfigureAwait(false);
    }

    private static string FormatBytes(long bytes)
    {
        string[] units = ["B", "KB", "MB", "GB"];
        var value = (double)bytes;
        var unitIndex = 0;
        while (value >= 1024 && unitIndex < units.Length - 1)
        {
            value /= 1024;
            unitIndex++;
        }

        return string.Create(CultureInfo.InvariantCulture, $"{value:0.##} {units[unitIndex]}");
    }
}
