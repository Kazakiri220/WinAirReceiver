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
    private readonly IFileExchangeProvider? fileExchangeProvider;
    private readonly bool fileUploadEnabled;
    private readonly bool statusPageEnabled;
    private readonly ILocalWebStatusProvider? statusProvider;
    private readonly long maxUploadBytes;
    private readonly int maxConcurrentClients;
    private readonly bool shortcutPullEnabled;
    private readonly string? shortcutPullKey;

    public HttpServer(
        IPAddress localAddress,
        int port,
        IStructuredLogger logger,
        IUploadHandler uploadHandler,
        bool fileUploadEnabled,
        long maxUploadBytes = DefaultMaxUploadBytes,
        int maxConcurrentClients = DefaultMaxConcurrentClients,
        ILocalWebStatusProvider? statusProvider = null,
        bool statusPageEnabled = false,
        IFileExchangeProvider? fileExchangeProvider = null,
        bool shortcutPullEnabled = false,
        string? shortcutPullKey = null)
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
        this.fileExchangeProvider = fileExchangeProvider;
        this.fileUploadEnabled = fileUploadEnabled;
        this.statusPageEnabled = statusPageEnabled;
        this.statusProvider = statusProvider;
        this.maxUploadBytes = maxUploadBytes;
        this.maxConcurrentClients = maxConcurrentClients;
        this.shortcutPullEnabled = shortcutPullEnabled;
        this.shortcutPullKey = shortcutPullKey;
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
                    catch (Exception ex) when (ex is not OperationCanceledException)
                    {
                        logger.Log("warning", LogStages.Http, "http_client_failed", new Dictionary<string, object?>
                        {
                            ["exceptionType"] = ex.GetType().FullName
                        });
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

            var safePath = HttpRouteLogSanitizer.Sanitize(request.Path);
            logger.Log("information", LogStages.Http, "http_request", new Dictionary<string, object?>
            {
                ["method"] = request.Method,
                ["path"] = safePath,
                ["headerNames"] = request.Headers.Keys.OrderBy(static name => name, StringComparer.OrdinalIgnoreCase).ToArray(),
                ["hasContentLength"] = request.GetHeaderValues("Content-Length").Count > 0,
                ["hasTransferEncoding"] = request.GetHeaderValues("Transfer-Encoding").Count > 0,
                ["hasFilenameHeader"] = request.GetHeaderValues("X-Filename").Count > 0,
                ["contentType"] = request.Path.StartsWith("/x/", StringComparison.Ordinal)
                    || string.Equals(request.Path, "/exchange/join", StringComparison.Ordinal)
                    ? null
                    : request.GetHeader("Content-Type")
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
                    ["path"] = safePath,
                    ["exceptionType"] = ex.GetType().FullName
                }, remoteIp: remoteIp);
                response = HttpResponse.Text(500, "Internal Server Error", "The receiver could not handle this request.");
            }

            try
            {
                await WriteResponseAsync(stream, response, cancellationToken).ConfigureAwait(false);
                await ShutdownSendQuietlyAsync(client, stream, cancellationToken).ConfigureAwait(false);
                logger.Log("information", LogStages.Http, "http_response", new Dictionary<string, object?>
                {
                    ["method"] = request.Method,
                    ["path"] = safePath,
                    ["status"] = response.StatusCode,
                    ["reason"] = response.ReasonPhrase
                }, remoteIp: remoteIp);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.Log("warning", LogStages.Http, "http_response_write_failed", new Dictionary<string, object?>
                {
                    ["method"] = request.Method,
                    ["path"] = safePath,
                    ["exceptionType"] = ex.GetType().FullName
                }, remoteIp: remoteIp);
            }
            finally
            {
                try
                {
                    await response.DisposeAsync().ConfigureAwait(false);
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    logger.Log("warning", LogStages.Http, "http_response_dispose_failed", new Dictionary<string, object?>
                    {
                        ["method"] = request.Method,
                        ["path"] = safePath,
                        ["exceptionType"] = ex.GetType().FullName
                    }, remoteIp: remoteIp);
                }
            }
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

        if (string.Equals(request.Path, "/shortcut/pull", StringComparison.Ordinal))
        {
            return HandleShortcutPullRequest(request);
        }

        if (fileExchangeProvider is not null
            && FileExchangeRouteParser.TryParsePath(request.Path, out var exchangeRoute))
        {
            if (!FileExchangeRouteParser.TryParse(request.Method, request.Path, out _))
            {
                return HttpResponse.Text(405, "Method Not Allowed", "Method not allowed.", new Dictionary<string, string>
                {
                    ["Allow"] = FileExchangeRouteParser.AllowedMethods(exchangeRoute.Kind)
                });
            }

            return exchangeRoute.Kind switch
            {
                FileExchangeRouteKind.Join => await HandleJoinRequestAsync(request, stream, remoteIp, cancellationToken).ConfigureAwait(false),
                FileExchangeRouteKind.Page => HandleExchangePageRequest(request, exchangeRoute, DateTimeOffset.UtcNow),
                FileExchangeRouteKind.State => HandleExchangeStateRequest(exchangeRoute, DateTimeOffset.UtcNow),
                FileExchangeRouteKind.Messages => await HandleExchangeMessageRequestAsync(request, stream, exchangeRoute, remoteIp, cancellationToken).ConfigureAwait(false),
                FileExchangeRouteKind.Bundle => await HandleExchangeBundleRequestAsync(request, exchangeRoute, DateTimeOffset.UtcNow, cancellationToken).ConfigureAwait(false),
                FileExchangeRouteKind.Preview => await HandleExchangeFileRequestAsync(request, exchangeRoute, DateTimeOffset.UtcNow, inlinePreview: true, cancellationToken).ConfigureAwait(false),
                FileExchangeRouteKind.File => await HandleExchangeFileRequestAsync(request, exchangeRoute, DateTimeOffset.UtcNow, inlinePreview: false, cancellationToken).ConfigureAwait(false),
                FileExchangeRouteKind.Upload => await HandleExchangeUploadRequestAsync(request, stream, exchangeRoute, remoteIp, cancellationToken).ConfigureAwait(false),
                _ => ExchangeNotFoundResponse()
            };
        }

        if (fileExchangeProvider is not null && request.Path.StartsWith("/x/", StringComparison.Ordinal))
        {
            return ExchangeNotFoundResponse();
        }

        return HttpResponse.Text(404, "Not Found", "Not found.");
    }

    private HttpResponse HandleExchangePageRequest(HttpRequest request, FileExchangeRoute route, DateTimeOffset now)
    {
        FileExchangeSnapshot? snapshot;
        try
        {
            snapshot = fileExchangeProvider!.TryGetSnapshot(route.Token!, now);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.Log("warning", LogStages.FileExchange, "file_exchange_snapshot_failed", new Dictionary<string, object?>
            {
                ["exceptionType"] = ex.GetType().FullName
            });
            return HttpResponse.Text(503, "Service Unavailable", "The file exchange is temporarily unavailable.", ExchangeHeaders());
        }

        if (snapshot is null)
        {
            return ExchangeNotFoundResponse();
        }

        var language = WebLanguage.Detect(request);
        return HttpResponse.Html(200, "OK", FileExchangePageRenderer.Render(route.Token!, snapshot, language), ExchangePageHeaders());
    }

    private HttpResponse HandleExchangeStateRequest(FileExchangeRoute route, DateTimeOffset now)
    {
        FileExchangeSnapshot? snapshot;
        try
        {
            snapshot = fileExchangeProvider!.TryGetSnapshot(route.Token!, now);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.Log("warning", LogStages.FileExchange, "file_exchange_snapshot_failed", new Dictionary<string, object?>
            {
                ["exceptionType"] = ex.GetType().FullName
            });
            return HttpResponse.Text(503, "Service Unavailable", "The file exchange is temporarily unavailable.", ExchangeHeaders());
        }

        if (snapshot is null)
        {
            return ExchangeNotFoundResponse();
        }

        var payload = new
        {
            expiresAtUtc = snapshot.ExpiresAt.ToUniversalTime(),
            allowUploads = snapshot.AllowUploads,
            files = snapshot.Files.Select(static file =>
            {
                var safeName = FileNameSanitizer.SanitizeForPresentation(file.DisplayName);
                if (safeName.Length == 0)
                {
                    safeName = "download";
                }

                return new
                {
                    fileId = file.FileId,
                    displayName = safeName,
                    length = file.Length,
                    canPreview = PreviewContentTypeResolver.CanPreviewInline(safeName)
                };
            }).ToArray(),
            messages = snapshot.Messages.Select(static message => new
            {
                messageId = message.MessageId,
                sender = message.Sender == SharedMessageSender.Pc ? "pc" : "remote",
                text = message.Text,
                createdAtUtc = message.CreatedAtUtc.ToUniversalTime()
            }).ToArray()
        };

        return HttpResponse.Json(200, "OK", payload, ExchangeHeaders());
    }

    private async Task<HttpResponse> HandleExchangeMessageRequestAsync(
        HttpRequest request,
        Stream stream,
        FileExchangeRoute route,
        string? remoteIp,
        CancellationToken cancellationToken)
    {
        if (request.GetHeaderValues("Transfer-Encoding").Count > 0)
        {
            return HttpResponse.Text(400, "Bad Request", "Malformed message request.", ExchangeHeaders());
        }

        if (!TryReadContentLength(request, out var contentLength, out var contentLengthError))
        {
            return string.Equals(contentLengthError, "missing", StringComparison.Ordinal)
                ? HttpResponse.Text(411, "Length Required", "Malformed message request.", ExchangeHeaders())
                : HttpResponse.Text(400, "Bad Request", "Malformed message request.", ExchangeHeaders());
        }

        if (contentLength > FormUrlEncodedParser.MaxMessageBodyBytes)
        {
            return HttpResponse.Text(413, "Payload Too Large", "Message text is too large.", ExchangeHeaders());
        }

        FileExchangeSnapshot? snapshot;
        try
        {
            snapshot = fileExchangeProvider!.TryGetSnapshot(route.Token!, DateTimeOffset.UtcNow);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.Log("warning", LogStages.FileExchange, "file_exchange_snapshot_failed", new Dictionary<string, object?>
            {
                ["exceptionType"] = ex.GetType().FullName
            });
            return HttpResponse.Text(503, "Service Unavailable", "The file exchange is temporarily unavailable.", ExchangeHeaders());
        }

        if (snapshot is null)
        {
            return ExchangeNotFoundResponse();
        }

        if (!snapshot.AllowUploads)
        {
            return HttpResponse.Text(403, "Forbidden", "Uploads are turned off for this exchange.", ExchangeHeaders());
        }

        var isJson = IsJsonContentType(request);
        var isForm = !isJson && IsJoinContentType(request);
        if (!isJson && !isForm)
        {
            return HttpResponse.Text(415, "Unsupported Media Type", "Unsupported message content type.", ExchangeHeaders());
        }

        var body = new HttpBodyStream(stream, request.BodyPrefix, contentLength);
        var bodyBytes = new byte[checked((int)contentLength)];
        var offset = 0;
        try
        {
            while (offset < bodyBytes.Length)
            {
                var read = await body.ReadAsync(bodyBytes.AsMemory(offset), cancellationToken).ConfigureAwait(false);
                if (read == 0)
                {
                    break;
                }

                offset += read;
            }

            if (offset != bodyBytes.Length || body.BytesRead != contentLength)
            {
                return HttpResponse.Text(400, "Bad Request", "Malformed message request.", ExchangeHeaders());
            }
        }
        catch (EndOfStreamException)
        {
            return HttpResponse.Text(400, "Bad Request", "Malformed message request.", ExchangeHeaders());
        }

        var parsed = isJson
            ? FormUrlEncodedParser.TryParseMessageJson(bodyBytes, out var text)
            : FormUrlEncodedParser.TryParseMessageForm(bodyBytes, out text);
        if (!parsed)
        {
            return HttpResponse.Text(400, "Bad Request", "Invalid message text.", ExchangeHeaders());
        }

        FileExchangeMessageResult result;
        try
        {
            result = fileExchangeProvider!.SubmitMessage(route.Token!, text, DateTimeOffset.UtcNow);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.Log("warning", LogStages.FileExchange, "file_exchange_message_failed", new Dictionary<string, object?>
            {
                ["exceptionType"] = ex.GetType().FullName
            }, remoteIp: remoteIp);
            return HttpResponse.Text(503, "Service Unavailable", "The file exchange is temporarily unavailable.", ExchangeHeaders());
        }

        logger.Log("information", LogStages.FileExchange, "file_exchange_message", new Dictionary<string, object?>
        {
            ["status"] = result.Status.ToString(),
            ["textBytes"] = Encoding.UTF8.GetByteCount(text)
        }, remoteIp: remoteIp);

        switch (result.Status)
        {
            case FileExchangeMessageStatus.NotFound:
                return ExchangeNotFoundResponse();
            case FileExchangeMessageStatus.Forbidden:
                return HttpResponse.Text(403, "Forbidden", "Uploads are turned off for this exchange.", ExchangeHeaders());
            case FileExchangeMessageStatus.InvalidText:
                return HttpResponse.Text(400, "Bad Request", "Invalid message text.", ExchangeHeaders());
            case FileExchangeMessageStatus.TooManyMessages:
                return HttpResponse.Text(429, "Too Many Requests", "Too many messages in this exchange.",
                    new Dictionary<string, string>(ExchangeHeaders(), StringComparer.OrdinalIgnoreCase)
                    {
                        ["Retry-After"] = "2"
                    });
            case FileExchangeMessageStatus.Success when result.Message is not null:
                if (WantsJsonResponse(request))
                {
                    return HttpResponse.Json(201, "Created", new
                    {
                        ok = true,
                        messageId = result.Message.MessageId
                    }, ExchangeHeaders());
                }

                var redirectHeaders = ExchangeHeaders();
                redirectHeaders["Location"] = "/x/" + Uri.EscapeDataString(route.Token!) + "/";
                return HttpResponse.Empty(303, "See Other", redirectHeaders);
            default:
                return HttpResponse.Text(503, "Service Unavailable", "The file exchange is temporarily unavailable.", ExchangeHeaders());
        }
    }

    private async Task<HttpResponse> HandleJoinRequestAsync(
        HttpRequest request,
        Stream stream,
        string? remoteIp,
        CancellationToken cancellationToken)
    {
        if (request.GetHeaderValues("Transfer-Encoding").Count > 0)
        {
            return HttpResponse.Text(400, "Bad Request", "Malformed join request.");
        }

        if (!TryReadContentLength(request, out var contentLength, out var contentLengthError))
        {
            return string.Equals(contentLengthError, "missing", StringComparison.Ordinal)
                ? HttpResponse.Text(411, "Length Required", "Malformed join request.")
                : HttpResponse.Text(400, "Bad Request", "Malformed join request.");
        }

        if (contentLength > FormUrlEncodedParser.MaxBodyBytes)
        {
            return HttpResponse.Text(413, "Payload Too Large", "Malformed join request.");
        }

        if (!IsJoinContentType(request))
        {
            return HttpResponse.Text(415, "Unsupported Media Type", "Malformed join request.");
        }

        var body = new HttpBodyStream(stream, request.BodyPrefix, contentLength);
        var bodyBytes = new byte[checked((int)contentLength)];
        var offset = 0;
        try
        {
            while (offset < bodyBytes.Length)
            {
                var read = await body.ReadAsync(bodyBytes.AsMemory(offset), cancellationToken).ConfigureAwait(false);
                if (read == 0)
                {
                    break;
                }

                offset += read;
            }

            if (offset != bodyBytes.Length || body.BytesRead != contentLength)
            {
                return HttpResponse.Text(400, "Bad Request", "Malformed join request.");
            }
        }
        catch (EndOfStreamException)
        {
            return HttpResponse.Text(400, "Bad Request", "Malformed join request.");
        }

        if (!FormUrlEncodedParser.TryParseJoinCode(bodyBytes, out var code))
        {
            return HttpResponse.Text(400, "Bad Request", "Malformed join request.");
        }

        JoinCodeRedemptionResult redemption;
        try
        {
            redemption = fileExchangeProvider!.RedeemJoinCode(code, remoteIp, DateTimeOffset.UtcNow);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.Log("warning", LogStages.FileExchange, "file_exchange_join_failed", new Dictionary<string, object?>
            {
                ["exceptionType"] = ex.GetType().FullName
            }, remoteIp: remoteIp);
            return HttpResponse.Text(503, "Service Unavailable", "The file exchange is temporarily unavailable.");
        }

        logger.Log("information", LogStages.FileExchange, "file_exchange_join_result", new Dictionary<string, object?>
        {
            ["status"] = redemption.Status.ToString()
        }, remoteIp: remoteIp);

        if (redemption.Status == JoinCodeRedemptionStatus.RateLimited)
        {
            return HttpResponse.Text(429, "Too Many Requests", "The join request could not be completed.", new Dictionary<string, string>
            {
                ["Cache-Control"] = "no-store",
                ["Retry-After"] = "2"
            });
        }

        if (redemption.Status != JoinCodeRedemptionStatus.Success || redemption.Token is null)
        {
            return HttpResponse.Text(404, "Not Found", "The join request could not be completed.", new Dictionary<string, string>
            {
                ["Cache-Control"] = "no-store",
                ["Referrer-Policy"] = "no-referrer",
                ["X-Content-Type-Options"] = "nosniff",
                ["X-Frame-Options"] = "DENY"
            });
        }

        var headers = ExchangeHeaders();
        headers["Location"] = "/x/" + Uri.EscapeDataString(redemption.Token) + "/";
        return HttpResponse.Empty(303, "See Other", headers);
    }

    private async Task<HttpResponse> HandleExchangeUploadRequestAsync(
        HttpRequest request,
        Stream stream,
        FileExchangeRoute route,
        string? remoteIp,
        CancellationToken cancellationToken)
    {
        FileExchangeSnapshot? snapshot;
        try
        {
            snapshot = fileExchangeProvider!.TryGetSnapshot(route.Token!, DateTimeOffset.UtcNow);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.Log("warning", LogStages.FileExchange, "file_exchange_upload_snapshot_failed", new Dictionary<string, object?>
            {
                ["exceptionType"] = ex.GetType().FullName
            });
            return HttpResponse.Text(503, "Service Unavailable", "The file exchange is temporarily unavailable.", ExchangeHeaders());
        }

        if (snapshot is null)
        {
            return ExchangeNotFoundResponse();
        }

        if (!snapshot.AllowUploads)
        {
            return HttpResponse.Text(403, "Forbidden", "Uploads are turned off for this exchange.", ExchangeHeaders());
        }

        return await HandleMultipartUploadRequestAsync(
            request,
            stream,
            remoteIp,
            cancellationToken,
            ExchangeHeaders(),
            route.Token).ConfigureAwait(false);
    }

    private async Task<HttpResponse> HandleExchangeBundleRequestAsync(
        HttpRequest request,
        FileExchangeRoute route,
        DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        FileExchangeSnapshot? snapshot;
        try
        {
            snapshot = fileExchangeProvider!.TryGetSnapshot(route.Token!, now);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.Log("warning", LogStages.FileExchange, "file_exchange_snapshot_failed", new Dictionary<string, object?>
            {
                ["exceptionType"] = ex.GetType().FullName
            });
            return HttpResponse.Text(503, "Service Unavailable", "The file exchange is temporarily unavailable.", ExchangeHeaders());
        }

        if (snapshot is null || snapshot.Files.Count == 0)
        {
            return ExchangeNotFoundResponse();
        }

        var firstFile = snapshot.Files[0];
        FileExchangeOpenResult openResult;
        try
        {
            openResult = await fileExchangeProvider.OpenReadAsync(
                route.Token!,
                firstFile.FileId,
                now,
                cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.Log("warning", LogStages.FileExchange, "file_download_open_failed", new Dictionary<string, object?>
            {
                ["exceptionType"] = ex.GetType().FullName
            });
            return HttpResponse.Text(503, "Service Unavailable", "The file bundle is temporarily unavailable.", ExchangeHeaders());
        }

        if (openResult.Status != FileExchangeOpenStatus.Success)
        {
            return openResult.Status switch
            {
                FileExchangeOpenStatus.NotFound or FileExchangeOpenStatus.Expired =>
                    ExchangeNotFoundResponse(),
                FileExchangeOpenStatus.Changed =>
                    HttpResponse.Text(410, "Gone", "The shared file changed. Start the exchange again.", ExchangeHeaders()),
                FileExchangeOpenStatus.TooManyDownloads =>
                    HttpResponse.Text(429, "Too Many Requests", "Too many downloads are active. Try again shortly.",
                        new Dictionary<string, string>(ExchangeHeaders(), StringComparer.OrdinalIgnoreCase)
                        {
                            ["Retry-After"] = "2"
                        }),
                _ => HttpResponse.Text(503, "Service Unavailable", "The file bundle is temporarily unavailable.", ExchangeHeaders())
            };
        }

        var firstLease = openResult.Lease;
        if (firstLease is null)
        {
            return HttpResponse.Text(503, "Service Unavailable", "The file bundle is temporarily unavailable.", ExchangeHeaders());
        }

        if (firstLease.Length != firstFile.Length || firstLease.LastWriteTimeUtc != firstFile.LastWriteTimeUtc)
        {
            await DisposeLeaseQuietlyAsync(firstLease).ConfigureAwait(false);
            return HttpResponse.Text(410, "Gone", "The shared file changed. Start the exchange again.", ExchangeHeaders());
        }

        var headers = ExchangeHeaders();
        headers["Content-Type"] = "application/zip";
        headers["Content-Disposition"] = ContentDispositionFormatter.Format("WinAirReceiver-files.zip");
        try
        {
            var body = new ZipBundleResponseBody(fileExchangeProvider, route.Token!, snapshot.Files, firstLease);
            return HttpResponse.ChunkedStream(
                200,
                "OK",
                headers,
                body,
                suppressBody: string.Equals(request.Method, "HEAD", StringComparison.OrdinalIgnoreCase));
        }
        catch
        {
            await DisposeLeaseQuietlyAsync(firstLease).ConfigureAwait(false);
            throw;
        }
    }

    private async Task<HttpResponse> HandleExchangeFileRequestAsync(
        HttpRequest request,
        FileExchangeRoute route,
        DateTimeOffset now,
        bool inlinePreview,
        CancellationToken cancellationToken)
    {
        FileExchangeSnapshot? snapshot;
        try
        {
            snapshot = fileExchangeProvider!.TryGetSnapshot(route.Token!, now);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.Log("warning", LogStages.FileExchange, "file_exchange_snapshot_failed", new Dictionary<string, object?>
            {
                ["exceptionType"] = ex.GetType().FullName
            });
            return HttpResponse.Text(503, "Service Unavailable", "The file exchange is temporarily unavailable.", ExchangeHeaders());
        }

        if (snapshot is null)
        {
            return ExchangeNotFoundResponse();
        }

        var file = snapshot.Files.FirstOrDefault(item =>
            string.Equals(item.FileId, route.FileId, StringComparison.Ordinal));
        if (file is null)
        {
            return ExchangeNotFoundResponse();
        }

        var rangeHeaders = request.GetHeaderValues("Range");
        if (rangeHeaders.Count > 1)
        {
            return RangeNotSatisfiable(file.Length);
        }

        var range = HttpByteRangeParser.Parse(rangeHeaders.Count == 0 ? null : rangeHeaders[0], file.Length);
        if (!range.IsSatisfiable)
        {
            return RangeNotSatisfiable(file.Length);
        }

        FileExchangeOpenResult openResult;
        try
        {
            openResult = await fileExchangeProvider.OpenReadAsync(
                route.Token!,
                route.FileId!,
                now,
                cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.Log("warning", LogStages.FileExchange, "file_download_open_failed", new Dictionary<string, object?>
            {
                ["exceptionType"] = ex.GetType().FullName
            });
            return HttpResponse.Text(503, "Service Unavailable", "The file is temporarily unavailable.", ExchangeHeaders());
        }

        if (openResult.Status != FileExchangeOpenStatus.Success)
        {
            return openResult.Status switch
            {
                FileExchangeOpenStatus.NotFound or FileExchangeOpenStatus.Expired =>
                    ExchangeNotFoundResponse(),
                FileExchangeOpenStatus.Changed =>
                    HttpResponse.Text(410, "Gone", "The shared file changed. Start the exchange again.", ExchangeHeaders()),
                FileExchangeOpenStatus.TooManyDownloads =>
                    HttpResponse.Text(429, "Too Many Requests", "Too many downloads are active. Try again shortly.",
                        new Dictionary<string, string>(ExchangeHeaders(), StringComparer.OrdinalIgnoreCase)
                        {
                            ["Retry-After"] = "2"
                        }),
                _ => HttpResponse.Text(503, "Service Unavailable", "The file is temporarily unavailable.", ExchangeHeaders())
            };
        }

        var lease = openResult.Lease;
        if (lease is null)
        {
            return HttpResponse.Text(503, "Service Unavailable", "The file is temporarily unavailable.", ExchangeHeaders());
        }

        if (lease.Length != file.Length || lease.LastWriteTimeUtc != file.LastWriteTimeUtc)
        {
            await DisposeLeaseQuietlyAsync(lease).ConfigureAwait(false);
            return HttpResponse.Text(410, "Gone", "The shared file changed. Start the exchange again.", ExchangeHeaders());
        }

        var headers = ExchangeHeaders();
        if (inlinePreview && PreviewContentTypeResolver.TryResolveInlineContentType(lease.DisplayName, out var previewContentType))
        {
            headers["Content-Type"] = previewContentType;
            headers["Content-Disposition"] = ContentDispositionFormatter.FormatInline(lease.DisplayName);
            headers["X-Frame-Options"] = "SAMEORIGIN";
            headers["Content-Security-Policy"] = "default-src 'none'; img-src 'self' data:; media-src 'self'; style-src 'unsafe-inline'; frame-ancestors 'self'; sandbox";
        }
        else
        {
            headers["Content-Type"] = "application/octet-stream";
            headers["Content-Disposition"] = ContentDispositionFormatter.Format(lease.DisplayName);
        }
        headers["Accept-Ranges"] = "bytes";
        headers["Last-Modified"] = lease.LastWriteTimeUtc.ToUniversalTime().ToString("R", CultureInfo.InvariantCulture);
        if (range.Kind == HttpByteRangeKind.Partial)
        {
            headers["Content-Range"] = string.Create(
                CultureInfo.InvariantCulture,
                $"bytes {range.Start}-{range.End}/{lease.Length}");
        }

        try
        {
            return HttpResponse.Stream(
                range.Kind == HttpByteRangeKind.Partial ? 206 : 200,
                range.Kind == HttpByteRangeKind.Partial ? "Partial Content" : "OK",
                headers,
                lease,
                range.Start,
                range.Length,
                suppressBody: string.Equals(request.Method, "HEAD", StringComparison.OrdinalIgnoreCase));
        }
        catch
        {
            await DisposeLeaseQuietlyAsync(lease).ConfigureAwait(false);
            throw;
        }
    }

    private static Dictionary<string, string> ExchangeHeaders()
    {
        return new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["Cache-Control"] = "no-store",
            ["Referrer-Policy"] = "no-referrer",
            ["X-Content-Type-Options"] = "nosniff",
            ["X-Frame-Options"] = "DENY",
            ["Content-Security-Policy"] = "default-src 'none'; style-src 'unsafe-inline'; img-src 'self' data:; form-action 'self'; base-uri 'none'; frame-ancestors 'none'"
        };
    }

    private static Dictionary<string, string> ExchangePageHeaders()
    {
        return new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["Cache-Control"] = "no-store",
            ["Referrer-Policy"] = "no-referrer",
            ["X-Content-Type-Options"] = "nosniff",
            ["X-Frame-Options"] = "DENY",
            ["Content-Security-Policy"] = "default-src 'none'; style-src 'unsafe-inline'; script-src 'unsafe-inline'; connect-src 'self'; img-src 'self' data:; form-action 'self'; base-uri 'none'; frame-ancestors 'none'"
        };
    }

    private static HttpResponse RangeNotSatisfiable(long fileLength)
    {
        var headers = ExchangeHeaders();
        headers["Content-Range"] = string.Create(CultureInfo.InvariantCulture, $"bytes */{fileLength}");
        return HttpResponse.Text(416, "Range Not Satisfiable", "The requested byte range is not satisfiable.", headers);
    }

    private static HttpResponse ExchangeNotFoundResponse()
    {
        return HttpResponse.Text(404, "Not Found", "Not found.", ExchangeHeaders());
    }

    private static async Task DisposeLeaseQuietlyAsync(SharedFileReadLease lease)
    {
        try
        {
            await lease.DisposeAsync().ConfigureAwait(false);
        }
        catch (Exception)
        {
        }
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

        var hasExchange = fileExchangeProvider is not null;
        if (!statusPageEnabled && !fileUploadEnabled && !hasExchange)
        {
            return HttpResponse.Text(403, "Forbidden", "Local web features are turned off on this receiver.");
        }

        var snapshot = GetStatusSnapshot();
        var language = WebLanguage.Detect(request);
        return HttpResponse.Html(200, "OK", LocalWebPageRenderer.Render(snapshot, statusPageEnabled, fileUploadEnabled, hasExchange, language), new Dictionary<string, string>
        {
            ["Cache-Control"] = "no-store",
            ["Referrer-Policy"] = "no-referrer",
            ["X-Content-Type-Options"] = "nosniff",
            ["X-Frame-Options"] = "DENY",
            ["Content-Security-Policy"] = "default-src 'self'; img-src 'self' data:; style-src 'unsafe-inline'; script-src 'unsafe-inline'; connect-src 'self'; form-action 'self'; base-uri 'none'; frame-ancestors 'none'"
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

    private HttpResponse HandleShortcutPullRequest(HttpRequest request)
    {
        if (!(string.Equals(request.Method, "GET", StringComparison.OrdinalIgnoreCase)
            || string.Equals(request.Method, "HEAD", StringComparison.OrdinalIgnoreCase)))
        {
            return HttpResponse.Text(405, "Method Not Allowed", "Method not allowed.", new Dictionary<string, string>
            {
                ["Allow"] = "GET, HEAD"
            });
        }

        var expectedKey = shortcutPullKey;
        if (!shortcutPullEnabled
            || string.IsNullOrEmpty(expectedKey)
            || !FileExchangeSecrets.IsValidFileId(expectedKey)
            || fileExchangeProvider is null)
        {
            return HttpResponse.Text(
                403,
                "Forbidden",
                "Shortcut file pull is disabled. Enable it in WinAirReceiver Settings first.",
                ExchangeHeaders());
        }

        var providedKey = TryGetQueryValue(request.Query, "key");
        if (string.IsNullOrEmpty(providedKey)
            || !FileExchangeSecrets.IsValidFileId(providedKey)
            || !CryptographicOperations.FixedTimeEquals(
                Encoding.ASCII.GetBytes(providedKey),
                Encoding.ASCII.GetBytes(expectedKey)))
        {
            return HttpResponse.Text(
                403,
                "Forbidden",
                "Invalid or missing shortcut key.",
                ExchangeHeaders());
        }

        var now = DateTimeOffset.UtcNow;
        var activeToken = fileExchangeProvider.TryGetActiveDirectToken(now);
        var snapshot = activeToken is null ? null : fileExchangeProvider.TryGetSnapshot(activeToken, now);
        if (activeToken is null || snapshot is null || snapshot.Files.Count == 0)
        {
            return HttpResponse.Text(
                404,
                "Not Found",
                "电脑端当前没有待接收的文件：请先在电脑 WinAirReceiver「互传」页添加文件或按 Ctrl+V 粘贴截图/文件后再试。\nNo files are currently shared on PC.",
                ExchangeHeaders());
        }

        var escapedToken = Uri.EscapeDataString(activeToken);
        string location;
        if (snapshot.Files.Count == 1)
        {
            var file = snapshot.Files[0];
            var safeName = FileNameSanitizer.SanitizeForPresentation(file.DisplayName);
            if (safeName.Length == 0)
            {
                safeName = "download";
            }

            location = string.Concat(
                "/x/",
                escapedToken,
                "/files/",
                Uri.EscapeDataString(file.FileId),
                "/",
                Uri.EscapeDataString(safeName));
        }
        else
        {
            location = string.Concat("/x/", escapedToken, "/bundle.zip");
        }

        var headers = ExchangeHeaders();
        headers["Location"] = location;
        return HttpResponse.Empty(302, "Found", headers);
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
        CancellationToken cancellationToken,
        IReadOnlyDictionary<string, string>? responseHeaders = null,
        string? exchangeToken = null)
    {
        if (request.GetHeaderValues("Transfer-Encoding").Count > 0)
        {
            return HttpResponse.Text(400, "Bad Request", "Unsupported Transfer-Encoding.", responseHeaders);
        }

        if (!TryReadContentLength(request, out var contentLength, out var contentLengthError))
        {
            return string.Equals(contentLengthError, "missing", StringComparison.Ordinal)
                ? HttpResponse.Text(411, "Length Required", "This upload needs a Content-Length. Use the browser upload page.", responseHeaders)
                : HttpResponse.Text(400, "Bad Request", "Malformed Content-Length.", responseHeaders);
        }

        if (contentLength > maxUploadBytes)
        {
            return HttpResponse.Text(
                413,
                "Payload Too Large",
                $"This file is larger than the receiver's upload limit ({FormatBytes(maxUploadBytes)}).",
                responseHeaders);
        }

        var contentTypes = request.GetHeaderValues("Content-Type");
        if (contentTypes.Count != 1 || string.IsNullOrWhiteSpace(contentTypes[0]))
        {
            return HttpResponse.Text(400, "Bad Request", "Multipart upload needs one Content-Type header.", responseHeaders);
        }

        if (uploadHandler is not IMultipartUploadHandler multipartUploadHandler)
        {
            return HttpResponse.Text(501, "Not Implemented", "Browser uploads are unavailable on this receiver.", responseHeaders);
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

        return StoredOrRejectedResponse(
            outcome,
            "upload.bin",
            responseHeaders,
            exchangeToken,
            WebLanguage.Detect(request),
            WantsJsonResponse(request));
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

        return TryGetQueryValue(request.Query, "filename");
    }

    private static string? TryGetQueryValue(string query, string keyName)
    {
        if (string.IsNullOrEmpty(query))
        {
            return null;
        }

        foreach (var part in query.Split('&', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var equals = part.IndexOf('=');
            var name = equals < 0 ? part : part[..equals];
            if (!string.Equals(PercentDecode(name), keyName, StringComparison.OrdinalIgnoreCase))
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

    private static HttpResponse RejectResponse(UploadOutcome outcome, IReadOnlyDictionary<string, string>? headers = null)
    {
        return outcome.RejectCode switch
        {
            UploadRejectCode.BadRequest => HttpResponse.Text(400, "Bad Request", outcome.RejectReason ?? "Bad upload request.", headers),
            UploadRejectCode.Conflict => HttpResponse.Text(409, "Conflict", outcome.RejectReason ?? "The receiver could not choose a safe destination filename.", headers),
            UploadRejectCode.Busy => HttpResponse.Text(503, "Service Unavailable", "The receiver is busy with other uploads. Try again in a moment.", headers),
            UploadRejectCode.InsufficientStorage => HttpResponse.Text(507, "Insufficient Storage", "Not enough free space on the receiving PC.", headers),
            UploadRejectCode.StorageUnavailable => HttpResponse.Text(503, "Service Unavailable", outcome.RejectReason ?? "The receiver could not store the uploaded file.", headers),
            _ => HttpResponse.Text(500, "Internal Server Error", "The receiver could not store the uploaded file.", headers)
        };
    }

    private static HttpResponse StoredOrRejectedResponse(
        UploadOutcome outcome,
        string fallbackFileName,
        IReadOnlyDictionary<string, string>? headers = null,
        string? exchangeToken = null,
        WebUiLanguage language = WebUiLanguage.English,
        bool wantsJson = false)
    {
        if (!outcome.Accepted)
        {
            return RejectResponse(outcome, headers);
        }

        var storedFileName = outcome.StoredAsFileName ?? fallbackFileName;
        if (exchangeToken is not null)
        {
            if (wantsJson)
            {
                var safeName = FileNameSanitizer.SanitizeForPresentation(storedFileName);
                if (safeName.Length == 0)
                {
                    safeName = "uploaded file";
                }

                return HttpResponse.Json(201, "Created", new
                {
                    ok = true,
                    storedAs = safeName
                }, headers);
            }

            return HttpResponse.Html(
                201,
                "Created",
                FileExchangePageRenderer.RenderUploadConfirmation(exchangeToken, storedFileName, language),
                headers);
        }

        var message = outcome.AdditionalFilePartsIgnored
            ? $"Stored as {storedFileName}. Only the first file was stored."
            : $"Stored as {storedFileName}.";
        return HttpResponse.Text(201, "Created", message, new Dictionary<string, string>
        {
            ["X-Stored-Filename"] = Uri.EscapeDataString(storedFileName)
        });
    }

    private static bool WantsJsonResponse(HttpRequest request)
    {
        if (string.Equals(request.GetHeader("X-Requested-With"), "XMLHttpRequest", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        var accept = request.GetHeader("Accept");
        return accept is not null && accept.Contains("application/json", StringComparison.OrdinalIgnoreCase);
    }

    private static bool IsJsonContentType(HttpRequest request)
    {
        return IsExpectedContentType(request, "application/json");
    }

    private static bool IsJoinContentType(HttpRequest request)
    {
        return IsExpectedContentType(request, "application/x-www-form-urlencoded");
    }

    private static bool IsExpectedContentType(HttpRequest request, string expectedMediaType)
    {
        var values = request.GetHeaderValues("Content-Type");
        if (values.Count != 1 || string.IsNullOrWhiteSpace(values[0]))
        {
            return false;
        }

        var segments = values[0].Split(';', StringSplitOptions.TrimEntries);
        if (segments.Length == 0
            || !string.Equals(segments[0], expectedMediaType, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        var charsetSeen = false;
        foreach (var segment in segments.Skip(1))
        {
            var equals = segment.IndexOf('=');
            if (equals <= 0 || charsetSeen && string.Equals(segment[..equals].Trim(), "charset", StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }

            var name = segment[..equals].Trim();
            var value = segment[(equals + 1)..].Trim();
            if (!string.Equals(name, "charset", StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }

            if (value.Length >= 2 && value[0] == '"' && value[^1] == '"')
            {
                value = value[1..^1];
            }

            if (!string.Equals(value, "utf-8", StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }

            charsetSeen = true;
        }

        return true;
    }

    internal static async Task WriteResponseAsync(Stream stream, HttpResponse response, CancellationToken cancellationToken)
    {
        var headers = new Dictionary<string, string>(response.Headers, StringComparer.OrdinalIgnoreCase);
        if (response.IsChunkedStreaming)
        {
            headers.Remove("Content-Length");
            headers["Transfer-Encoding"] = "chunked";
        }
        else
        {
            headers["Content-Length"] = response.ContentLength.ToString(CultureInfo.InvariantCulture);
        }

        headers["Connection"] = "close";
        headers["Server"] = "WinAirReceiver";
        ValidateHeader(response.ReasonPhrase, isName: false);
        foreach (var header in headers)
        {
            ValidateHeader(header.Key, isName: true);
            ValidateHeader(header.Value, isName: false);
        }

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
        if (!response.SuppressBody && response.IsChunkedStreaming && response.StreamingBody is not null)
        {
            await using var chunkedStream = new ChunkedEncodingWriteStream(stream);
            await response.StreamingBody.WriteToAsync(chunkedStream, cancellationToken).ConfigureAwait(false);
            await chunkedStream.FinishAsync(cancellationToken).ConfigureAwait(false);
        }
        else if (!response.SuppressBody && response.StreamingBody is not null)
        {
            await response.StreamingBody.WriteToAsync(stream, cancellationToken).ConfigureAwait(false);
        }
        else if (!response.SuppressBody && response.Body.Length > 0)
        {
            await stream.WriteAsync(response.Body, cancellationToken).ConfigureAwait(false);
        }

        await stream.FlushAsync(cancellationToken).ConfigureAwait(false);
    }

    private sealed class ChunkedEncodingWriteStream(Stream inner) : Stream
    {
        private static readonly byte[] Crlf = [(byte)'\r', (byte)'\n'];
        private static readonly byte[] FinalChunk = "0\r\n\r\n"u8.ToArray();

        private readonly byte[] buffer = new byte[64 * 1024];
        private int buffered;

        public override bool CanRead => false;

        public override bool CanSeek => false;

        public override bool CanWrite => true;

        public override long Length => throw new NotSupportedException();

        public override long Position
        {
            get => throw new NotSupportedException();
            set => throw new NotSupportedException();
        }

        public override void Flush()
        {
        }

        public override async Task FlushAsync(CancellationToken cancellationToken)
        {
            if (buffered > 0)
            {
                var count = buffered;
                buffered = 0;
                await WriteChunkAsync(buffer.AsMemory(0, count), cancellationToken).ConfigureAwait(false);
            }

            await inner.FlushAsync(cancellationToken).ConfigureAwait(false);
        }

        public override void Write(byte[] source, int offset, int count)
        {
            ValidateBufferArguments(source, offset, count);
            Write(source.AsSpan(offset, count));
        }

        public override void Write(ReadOnlySpan<byte> data)
        {
            while (!data.IsEmpty)
            {
                var space = buffer.Length - buffered;
                if (space == 0)
                {
                    WriteChunkSync(buffer.AsSpan(0, buffered));
                    buffered = 0;
                    space = buffer.Length;
                }

                var toCopy = Math.Min(space, data.Length);
                data[..toCopy].CopyTo(buffer.AsSpan(buffered));
                buffered += toCopy;
                data = data[toCopy..];
            }
        }

        public override ValueTask WriteAsync(ReadOnlyMemory<byte> data, CancellationToken cancellationToken = default)
        {
            return data.IsEmpty ? ValueTask.CompletedTask : WriteAsyncCore(data, cancellationToken);
        }

        public override Task WriteAsync(byte[] source, int offset, int count, CancellationToken cancellationToken)
        {
            ValidateBufferArguments(source, offset, count);
            return WriteAsync(source.AsMemory(offset, count), cancellationToken).AsTask();
        }

        public async ValueTask FinishAsync(CancellationToken cancellationToken)
        {
            if (buffered > 0)
            {
                var count = buffered;
                buffered = 0;
                await WriteChunkAsync(buffer.AsMemory(0, count), cancellationToken).ConfigureAwait(false);
            }

            await inner.WriteAsync(FinalChunk, cancellationToken).ConfigureAwait(false);
            await inner.FlushAsync(cancellationToken).ConfigureAwait(false);
        }

        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

        public override void SetLength(long value) => throw new NotSupportedException();

        private void WriteChunkSync(ReadOnlySpan<byte> payload)
        {
            if (payload.IsEmpty)
            {
                return;
            }

            var header = Encoding.ASCII.GetBytes(string.Create(CultureInfo.InvariantCulture, $"{payload.Length:X}\r\n"));
            inner.Write(header);
            inner.Write(payload);
            inner.Write(Crlf);
        }

        private async ValueTask WriteAsyncCore(ReadOnlyMemory<byte> data, CancellationToken cancellationToken)
        {
            if (buffered > 0)
            {
                var count = buffered;
                buffered = 0;
                await WriteChunkAsync(buffer.AsMemory(0, count), cancellationToken).ConfigureAwait(false);
            }

            await WriteChunkAsync(data, cancellationToken).ConfigureAwait(false);
        }

        private async ValueTask WriteChunkAsync(ReadOnlyMemory<byte> payload, CancellationToken cancellationToken)
        {
            if (payload.IsEmpty)
            {
                return;
            }

            var header = Encoding.ASCII.GetBytes(string.Create(CultureInfo.InvariantCulture, $"{payload.Length:X}\r\n"));
            await inner.WriteAsync(header, cancellationToken).ConfigureAwait(false);
            await inner.WriteAsync(payload, cancellationToken).ConfigureAwait(false);
            await inner.WriteAsync(Crlf, cancellationToken).ConfigureAwait(false);
        }
    }

    private static async Task ShutdownSendQuietlyAsync(TcpClient client, Stream stream, CancellationToken cancellationToken)
    {
        try
        {
            client.Client.Shutdown(SocketShutdown.Send);
            using var drainTimeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            drainTimeout.CancelAfter(TimeSpan.FromMilliseconds(200));
            var scratch = new byte[4096];
            var remaining = 64 * 1024;
            while (remaining > 0)
            {
                var read = await stream.ReadAsync(scratch.AsMemory(0, Math.Min(scratch.Length, remaining)), drainTimeout.Token).ConfigureAwait(false);
                if (read == 0)
                {
                    break;
                }

                remaining -= read;
            }
        }
        catch (Exception)
        {
        }
    }

    private static void ValidateHeader(string value, bool isName)
    {
        ArgumentNullException.ThrowIfNull(value);
        if (value.Length == 0 && isName)
        {
            throw new InvalidOperationException("HTTP response header name cannot be empty.");
        }

        foreach (var character in value)
        {
            if (isName
                ? !IsHeaderNameCharacter(character)
                : character is '\r' or '\n' or '\0' || character < 0x20 && character != '\t')
            {
                throw new InvalidOperationException("HTTP response contains an invalid header component.");
            }
        }
    }

    private static bool IsHeaderNameCharacter(char value)
    {
        return value is >= 'a' and <= 'z'
            or >= 'A' and <= 'Z'
            or >= '0' and <= '9'
            or '!'
            or '#'
            or '$'
            or '%'
            or '&'
            or '\''
            or '*'
            or '+'
            or '-'
            or '.'
            or '^'
            or '_'
            or '`'
            or '|'
            or '~';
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
