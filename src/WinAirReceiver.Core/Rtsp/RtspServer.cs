// SPDX-License-Identifier: GPL-3.0-or-later

using System.Globalization;
using System.Net;
using System.Net.Sockets;
using WinAirReceiver.Audio;
using WinAirReceiver.Control;
using WinAirReceiver.Diagnostics;
using WinAirReceiver.Playback;
using WinAirReceiver.Raop;
using WinAirReceiver.Sdp;

namespace WinAirReceiver.Rtsp;

public sealed class RtspServer
{
    private const string PublicMethods = "ANNOUNCE, SETUP, RECORD, PAUSE, FLUSH, TEARDOWN, OPTIONS, GET_PARAMETER, SET_PARAMETER, POST, GET";
    public const int DefaultMaxConcurrentClients = 16;

    private readonly IPAddress localAddress;
    private readonly int port;
    private readonly int maxConcurrentClients;
    private readonly IStructuredLogger logger;
    private readonly IAppleChallengeResponder? challengeResponder;
    private readonly IRaopAesKeyDecryptor? aesKeyDecryptor;
    private readonly IPcmAudioSink? audioSink;
    private readonly INowPlayingSink? nowPlayingSink;
    private readonly IDacpRemoteControlSink? dacpRemoteControlSink;
    private readonly IRtspRequestAuthenticator? requestAuthenticator;
    private readonly Action<RtspRuntimeActivity>? runtimeActivitySink;
    private readonly IPipelineMetricsSink? pipelineMetricsSink;
    private readonly object activeSessionLock = new();
    private readonly object playbackVolumeLock = new();
    private RtspSessionState? activeSession;
    private double retainedPlaybackLinearGain = 1.0;
    private bool retainedPlaybackMuted;
    private bool hasRetainedPlaybackVolume;

    public RtspServer(
        IPAddress localAddress,
        int port,
        IStructuredLogger logger,
        IAppleChallengeResponder? challengeResponder = null,
        IRaopAesKeyDecryptor? aesKeyDecryptor = null,
        IPcmAudioSink? audioSink = null,
        INowPlayingSink? nowPlayingSink = null,
        IDacpRemoteControlSink? dacpRemoteControlSink = null,
        IRtspRequestAuthenticator? requestAuthenticator = null,
        Action<RtspRuntimeActivity>? runtimeActivitySink = null,
        int maxConcurrentClients = DefaultMaxConcurrentClients,
        IPipelineMetricsSink? pipelineMetricsSink = null)
    {
        if (maxConcurrentClients <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(maxConcurrentClients), "RTSP concurrent client cap must be positive.");
        }

        this.localAddress = localAddress;
        this.port = port;
        this.maxConcurrentClients = maxConcurrentClients;
        this.logger = logger;
        this.challengeResponder = challengeResponder;
        this.aesKeyDecryptor = aesKeyDecryptor;
        this.audioSink = audioSink;
        this.nowPlayingSink = nowPlayingSink;
        this.dacpRemoteControlSink = dacpRemoteControlSink;
        this.requestAuthenticator = requestAuthenticator;
        this.runtimeActivitySink = runtimeActivitySink;
        this.pipelineMetricsSink = pipelineMetricsSink;
    }

    public async Task RunAsync(CancellationToken cancellationToken)
    {
        var listener = new TcpListener(localAddress, port);
        listener.Server.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, true);
        listener.Start();

        logger.Log("information", LogStages.Rtsp, "rtsp_listener_started", new Dictionary<string, object?>
        {
                ["address"] = localAddress.ToString(),
                ["addressFamily"] = localAddress.AddressFamily.ToString(),
                ["port"] = port,
                ["appleChallengeResponder"] = challengeResponder is not null,
                ["raopAesKeyDecryptor"] = aesKeyDecryptor is not null,
                ["pcmAudioSink"] = audioSink?.Name,
                ["nowPlayingSink"] = nowPlayingSink is not null,
                ["dacpRemoteControlSink"] = dacpRemoteControlSink is not null,
                ["rtspAuthentication"] = requestAuthenticator?.IsEnabled == true,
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
                    logger.Log("warning", LogStages.Rtsp, "rtsp_connection_cap_exceeded", new Dictionary<string, object?>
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
            lock (activeSessionLock)
            {
                activeSession?.Dispose();
                activeSession = null;
            }
        }
    }

    private async Task HandleClientAsync(TcpClient client, CancellationToken cancellationToken)
    {
        var remoteEndPoint = client.Client.RemoteEndPoint as IPEndPoint;
        var localEndPoint = client.Client.LocalEndPoint as IPEndPoint;
        var sessionLocalAddress = ResolveSessionLocalAddress(localEndPoint?.Address);
        var remoteIp = remoteEndPoint?.Address.ToString();
        using (client)
        using (var stream = client.GetStream())
        using (var session = new RtspSessionState(sessionLocalAddress, audioSink, pipelineMetricsSink))
        {
            logger.Log("information", LogStages.Session, "client_connected", new Dictionary<string, object?>
            {
                ["remote"] = remoteEndPoint?.ToString(),
                ["local"] = localEndPoint?.ToString(),
                ["localAddress"] = sessionLocalAddress.ToString(),
                ["localAddressFamily"] = sessionLocalAddress.AddressFamily.ToString()
            }, session.SessionId, remoteIp);

            var closeAfterResponse = false;
            while (!cancellationToken.IsCancellationRequested && !closeAfterResponse)
            {
                RtspRequest? request;
                try
                {
                    request = await RtspMessageReader.ReadAsync(stream, cancellationToken).ConfigureAwait(false);
                    if (request is null)
                    {
                        break;
                    }
                }
                catch (Exception ex) when (ex is IOException or RtspParseException or SocketException)
                {
                    logger.Log("warning", LogStages.Rtsp, "rtsp_read_failed", new Dictionary<string, object?>
                    {
                        ["message"] = ex.Message
                    }, session.SessionId, remoteIp);
                    break;
                }

                logger.Log("information", LogStages.Rtsp, "rtsp_request", new Dictionary<string, object?>
                {
                    ["method"] = request.Method,
                    ["uri"] = request.RequestUri,
                    ["cseq"] = request.GetHeader("CSeq"),
                    ["contentLength"] = request.BodyBytes.Length,
                    ["contentType"] = request.GetHeader("Content-Type"),
                    ["headerNames"] = request.Headers.Keys.OrderBy(static h => h, StringComparer.OrdinalIgnoreCase).ToArray(),
                    ["hasAppleChallenge"] = request.GetHeader("Apple-Challenge") is not null,
                    ["hasDacpId"] = request.GetHeader("DACP-ID") is not null,
                    ["hasActiveRemote"] = request.GetHeader("Active-Remote") is not null,
                    ["hasAuthorization"] = request.GetHeader("Authorization") is not null
                }, session.SessionId, remoteIp);

                if (TryCreateAuthenticationChallenge(request, session, remoteIp, out var authenticationResponse))
                {
                    await RtspMessageWriter.WriteAsync(stream, request, authenticationResponse, cancellationToken).ConfigureAwait(false);
                    LogRtspResponse(request, authenticationResponse, session, remoteIp);
                    continue;
                }

                var receivedDacpHeaders = CaptureDacpRemoteControlHeaders(request, session, remoteIp);
                if (receivedDacpHeaders && IsActiveSession(session))
                {
                    PublishDacpRemoteControl(session, remoteIp);
                }

                var response = HandleRequest(request, session, remoteIp, out closeAfterResponse);
                await RtspMessageWriter.WriteAsync(stream, request, response, cancellationToken).ConfigureAwait(false);
                LogRtspResponse(request, response, session, remoteIp);
            }

            var wasActiveSession = ClearActiveSession(session);
            if (!closeAfterResponse && wasActiveSession)
            {
                ResetAudioSink("disconnect", session, remoteIp);
                ResetNowPlaying("disconnect", session, remoteIp);
                ResetPlaybackVolume("disconnect", session, remoteIp);
                ClearDacpRemoteControl("disconnect", session, remoteIp);
            }

            logger.Log("information", LogStages.Session, "client_disconnected", sessionId: session.SessionId, remoteIp: remoteIp);
        }
    }

    private void ReplaceActiveSession(RtspSessionState session, string? remoteIp)
    {
        lock (activeSessionLock)
        {
            if (ReferenceEquals(activeSession, session))
            {
                return;
            }

            if (activeSession is not null)
            {
                logger.Log("information", LogStages.Session, "active_session_replaced", new Dictionary<string, object?>
                {
                    ["oldSessionId"] = activeSession.SessionId,
                    ["newSessionId"] = session.SessionId
                }, session.SessionId, remoteIp);
                ResetAudioSink("session_replaced", activeSession, remoteIp);
                ResetNowPlaying("session_replaced", activeSession, remoteIp);
                ResetPlaybackVolume("session_replaced", activeSession, remoteIp);
                ClearDacpRemoteControl("session_replaced", activeSession, remoteIp);
                activeSession.Dispose();
            }

            activeSession = session;
        }
    }

    private bool ClearActiveSession(RtspSessionState session)
    {
        lock (activeSessionLock)
        {
            if (ReferenceEquals(activeSession, session))
            {
                activeSession = null;
                return true;
            }
        }

        return false;
    }

    private bool IsActiveSession(RtspSessionState session)
    {
        lock (activeSessionLock)
        {
            return ReferenceEquals(activeSession, session);
        }
    }

    private bool TryCreateAuthenticationChallenge(
        RtspRequest request,
        RtspSessionState session,
        string? remoteIp,
        out RtspResponse response)
    {
        response = RtspResponse.Ok();
        if (requestAuthenticator?.IsEnabled != true
            || session.IsAuthenticated)
        {
            return false;
        }

        var result = requestAuthenticator.Authenticate(request);
        if (result.Succeeded)
        {
            session.MarkAuthenticated();
            logger.Log("information", LogStages.Rtsp, "rtsp_authentication_succeeded", new Dictionary<string, object?>
            {
                ["method"] = request.Method
            }, session.SessionId, remoteIp);
            return false;
        }

        var details = new Dictionary<string, object?>
        {
            ["method"] = request.Method,
            ["reason"] = result.FailureReason,
            ["hasAuthorization"] = request.GetHeader("Authorization") is not null
        };
        if (result.Diagnostics is not null)
        {
            details["diagnostics"] = result.Diagnostics;
        }

        logger.Log(
            string.Equals(result.FailureReason, "missing_authorization", StringComparison.Ordinal)
                ? "information"
                : "warning",
            LogStages.Rtsp,
            "rtsp_authentication_challenge",
            details,
            session.SessionId,
            remoteIp);

        response = RtspResponse.Unauthorized(new Dictionary<string, string>
        {
            ["WWW-Authenticate"] = requestAuthenticator.CreateChallengeHeader()
        });
        return true;
    }

    private void LogRtspResponse(RtspRequest request, RtspResponse response, RtspSessionState session, string? remoteIp)
    {
        logger.Log("information", LogStages.Rtsp, "rtsp_response", new Dictionary<string, object?>
        {
            ["method"] = request.Method,
            ["status"] = response.StatusCode,
            ["reason"] = response.ReasonPhrase,
            ["headerNames"] = response.Headers.Keys.OrderBy(static h => h, StringComparer.OrdinalIgnoreCase).ToArray(),
            ["hasAppleResponse"] = response.Headers.ContainsKey("Apple-Response"),
            ["hasAuthenticationChallenge"] = response.Headers.ContainsKey("WWW-Authenticate")
        }, session.SessionId, remoteIp);
    }

    private RtspResponse HandleRequest(RtspRequest request, RtspSessionState session, string? remoteIp, out bool closeAfterResponse)
    {
        closeAfterResponse = false;
        var method = request.Method.ToUpperInvariant();

        return method switch
        {
            "OPTIONS" => HandleOptions(request, session, remoteIp),
            "ANNOUNCE" => HandleAnnounce(request, session, remoteIp),
            "SETUP" => HandleSetup(request, session, remoteIp),
            "RECORD" => HandleRecord(session, remoteIp),
            "PAUSE" => HandlePause(session, remoteIp),
            "FLUSH" => HandleFlush(session, remoteIp),
            "TEARDOWN" => HandleTeardown(session, remoteIp, out closeAfterResponse),
            "GET_PARAMETER" => RtspResponse.Ok(),
            "SET_PARAMETER" => HandleSetParameter(request, session, remoteIp),
            _ => RtspResponse.NotImplemented()
        };
    }

    private bool CaptureDacpRemoteControlHeaders(RtspRequest request, RtspSessionState session, string? remoteIp)
    {
        var dacpId = request.GetHeader("DACP-ID");
        var activeRemote = request.GetHeader("Active-Remote");
        if (string.IsNullOrWhiteSpace(dacpId) || string.IsNullOrWhiteSpace(activeRemote))
        {
            return false;
        }

        var remoteControl = new DacpRemoteControlSession(dacpId.Trim(), activeRemote.Trim(), remoteIp, DateTimeOffset.Now, session.LocalAddress);
        if (session.ConfigureDacpRemoteControl(remoteControl))
        {
            logger.Log("information", LogStages.Control, "dacp_remote_control_headers_received", new Dictionary<string, object?>
            {
                ["method"] = request.Method,
                ["localAddress"] = remoteControl.LocalAddress?.ToString(),
                ["localAddressFamily"] = remoteControl.LocalAddress?.AddressFamily.ToString(),
                ["dacpIdLength"] = remoteControl.DacpIdLength,
                ["activeRemoteLength"] = remoteControl.ActiveRemoteLength
            }, session.SessionId, remoteIp);
        }

        return true;
    }

    private void PublishDacpRemoteControl(RtspSessionState session, string? remoteIp)
    {
        if (dacpRemoteControlSink is null || session.DacpRemoteControl is null)
        {
            return;
        }

        try
        {
            dacpRemoteControlSink.UpdateSession(session.DacpRemoteControl);
        }
        catch (Exception ex) when (ex is InvalidOperationException or ObjectDisposedException or ArgumentException)
        {
            logger.Log("warning", LogStages.Control, "dacp_remote_control_update_failed", new Dictionary<string, object?>
            {
                ["message"] = ex.Message
            }, session.SessionId, remoteIp);
        }
    }

    private RtspResponse HandleOptions(RtspRequest request, RtspSessionState session, string? remoteIp)
    {
        var headers = new Dictionary<string, string> { ["Public"] = PublicMethods };
        if (request.GetHeader("Apple-Challenge") is { Length: > 0 } challenge)
        {
            if (challengeResponder is null)
            {
                logger.Log("warning", LogStages.Rtsp, "apple_challenge_missing_responder", sessionId: session.SessionId, remoteIp: remoteIp);
            }
            else
            {
                try
                {
                    var response = challengeResponder.CreateResponse(challenge, session.LocalAddress);
                    if (!string.IsNullOrWhiteSpace(response))
                    {
                        headers["Apple-Response"] = response;
                        logger.Log("information", LogStages.Rtsp, "apple_challenge_response_created", sessionId: session.SessionId, remoteIp: remoteIp);
                    }
                }
                catch (Exception ex) when (ex is FormatException or ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception)
                {
                    logger.Log("error", LogStages.Rtsp, "apple_challenge_response_failed", new Dictionary<string, object?>
                    {
                        ["message"] = ex.Message
                    }, session.SessionId, remoteIp);
                }
            }
        }

        return RtspResponse.Ok(headers);
    }

    private IPAddress ResolveSessionLocalAddress(IPAddress? endpointAddress)
    {
        if (endpointAddress is not null && !IsWildcardAddress(endpointAddress))
        {
            return endpointAddress;
        }

        return localAddress;
    }

    private static bool IsWildcardAddress(IPAddress address)
    {
        return IPAddress.Any.Equals(address) || IPAddress.IPv6Any.Equals(address);
    }

    private RtspResponse HandleAnnounce(RtspRequest request, RtspSessionState session, string? remoteIp)
    {
        try
        {
            var sdp = SdpParser.Parse(request.Body);
            var fmtpValue = sdp.GetAttribute("fmtp");
            RaopFmtp? fmtp = null;
            RaopAudioFormat? audioFormat = null;
            if (!string.IsNullOrWhiteSpace(fmtpValue))
            {
                fmtp = RaopFmtp.Parse(fmtpValue);
                if (!RaopAudioFormat.TryCreate(fmtp, out audioFormat, out var fmtpError))
                {
                    logger.Log("warning", LogStages.Rtsp, "announce_fmtp_unsupported", new Dictionary<string, object?>
                    {
                        ["message"] = fmtpError,
                        ["valueCount"] = fmtp.Values.Count
                    }, session.SessionId, remoteIp);
                }
            }

            logger.Log("information", LogStages.Rtsp, "announce_sdp", new Dictionary<string, object?>
            {
                ["hasAesIv"] = sdp.GetAttribute("aesiv") is not null,
                ["hasRsaAesKey"] = sdp.GetAttribute("rsaaeskey") is not null,
                ["fmtpSampleRate"] = fmtp?.SampleRate,
                ["fmtpSampleSize"] = fmtp?.SampleSize,
                ["fmtpSamplesPerFrame"] = fmtp?.SamplesPerFrame
            }, session.SessionId, remoteIp);

            session.ConfigureAudioStream(audioFormat is null ? null : CreateAudioStreamContext(sdp, audioFormat, session, remoteIp));
        }
        catch (Exception ex) when (ex is FormatException or ArgumentException)
        {
            session.ConfigureAudioStream(null);
            logger.Log("warning", LogStages.Rtsp, "announce_sdp_parse_failed", new Dictionary<string, object?>
            {
                ["message"] = ex.Message
            }, session.SessionId, remoteIp);
        }

        return RtspResponse.Ok();
    }

    private RaopAudioStreamContext CreateAudioStreamContext(SdpSession sdp, RaopAudioFormat audioFormat, RtspSessionState session, string? remoteIp)
    {
        byte[]? aesIv = null;
        byte[]? aesKey = null;
        int? encryptedAesKeyBytes = null;
        string? configurationWarning = null;

        var aesIvValue = sdp.GetAttribute("aesiv");
        var rsaAesKeyValue = sdp.GetAttribute("rsaaeskey");
        var encryptionEnabled = !string.IsNullOrWhiteSpace(aesIvValue)
            || !string.IsNullOrWhiteSpace(rsaAesKeyValue);
        if (!string.IsNullOrWhiteSpace(aesIvValue))
        {
            aesIv = RaopBase64.Decode(aesIvValue);
        }

        if (!string.IsNullOrWhiteSpace(rsaAesKeyValue))
        {
            var encryptedAesKey = RaopBase64.Decode(rsaAesKeyValue);
            encryptedAesKeyBytes = encryptedAesKey.Length;
            if (aesKeyDecryptor is null)
            {
                configurationWarning = "missing_raop_aes_key_decryptor";
                logger.Log("warning", LogStages.Rtsp, "raop_audio_key_decryptor_missing", new Dictionary<string, object?>
                {
                    ["encryptedAesKeyBytes"] = encryptedAesKeyBytes
                }, session.SessionId, remoteIp);
            }
            else
            {
                try
                {
                    aesKey = aesKeyDecryptor.DecryptAesKey(encryptedAesKey);
                }
                catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception or System.Security.Cryptography.CryptographicException)
                {
                    configurationWarning = "aes_key_decrypt_failed";
                    logger.Log("warning", LogStages.Rtsp, "raop_audio_key_decrypt_failed", new Dictionary<string, object?>
                    {
                        ["encryptedAesKeyBytes"] = encryptedAesKeyBytes,
                        ["message"] = ex.Message
                    }, session.SessionId, remoteIp);
                }
            }
        }
        else if (encryptionEnabled)
        {
            configurationWarning = "missing_rsaaeskey";
        }

        var audioStream = new RaopAudioStreamContext(audioFormat, aesKey, aesIv, encryptionEnabled);
        logger.Log("information", LogStages.Rtsp, "raop_audio_stream_configured", new Dictionary<string, object?>
        {
            ["payloadType"] = audioFormat.PayloadType,
            ["sampleRate"] = audioFormat.SampleRate,
            ["sampleSize"] = audioFormat.SampleSize,
            ["channels"] = audioFormat.Channels,
            ["samplesPerFrame"] = audioFormat.SamplesPerFrame,
            ["aesIvBytes"] = audioStream.AesIvBytes,
            ["rsaEncryptedAesKeyBytes"] = encryptedAesKeyBytes,
            ["aesKeyBytes"] = audioStream.AesKeyBytes,
            ["encryptionEnabled"] = audioStream.EncryptionEnabled,
            ["decryptReady"] = audioStream.CanDecrypt,
            ["decryptUnavailableReason"] = audioStream.DecryptUnavailableReason,
            ["configurationWarning"] = configurationWarning
        }, session.SessionId, remoteIp);

        return audioStream;
    }

    private RtspResponse HandleSetParameter(RtspRequest request, RtspSessionState session, string? remoteIp)
    {
        var contentType = NormalizeContentType(request.GetHeader("Content-Type"));
        if (IsTextParameters(contentType, request.Body))
        {
            HandleTextParameters(request, session, remoteIp);
        }
        else if (string.Equals(contentType, "application/x-dmap-tagged", StringComparison.Ordinal))
        {
            HandleDmapTaggedMetadata(request, session, remoteIp);
        }
        else if (contentType.StartsWith("image/", StringComparison.Ordinal))
        {
            HandleArtworkParameter(request, contentType, session, remoteIp);
        }
        else
        {
            logger.Log("information", LogStages.Playback, "now_playing_parameter_ignored", new Dictionary<string, object?>
            {
                ["contentType"] = contentType.Length == 0 ? null : contentType,
                ["bytes"] = request.BodyBytes.Length
            }, session.SessionId, remoteIp);
        }

        return RtspResponse.Ok();
    }

    private void HandleTextParameters(RtspRequest request, RtspSessionState session, string? remoteIp)
    {
        var parameters = TextParametersParser.Parse(request.Body);
        if (TryCreateVolume(parameters, out var volume))
        {
            var linearGain = ConvertVolumeToLinearGain(volume);
            RetainPlaybackVolume(linearGain, volume.Muted == true);
            SetPlaybackVolume(linearGain, volume.Muted == true, session, remoteIp);
            UpdateNowPlayingSink(sink => sink.UpdateVolume(volume), "volume", session, remoteIp);
            logger.Log("information", LogStages.Playback, "now_playing_volume", new Dictionary<string, object?>
            {
                ["volumeDb"] = volume.Decibels,
                ["muted"] = volume.Muted,
                ["linearGain"] = linearGain
            }, session.SessionId, remoteIp);
        }

        if (TryCreateProgress(parameters, session, out var progress))
        {
            UpdateNowPlayingSink(sink => sink.UpdateProgress(progress), "progress", session, remoteIp);
            logger.Log("information", LogStages.Playback, "now_playing_progress", new Dictionary<string, object?>
            {
                ["startRtpTime"] = progress.StartRtpTime,
                ["currentRtpTime"] = progress.CurrentRtpTime,
                ["endRtpTime"] = progress.EndRtpTime,
                ["sampleRate"] = progress.SampleRate,
                ["positionSeconds"] = progress.Position.TotalSeconds,
                ["durationSeconds"] = progress.Duration.TotalSeconds
            }, session.SessionId, remoteIp);
        }
    }

    private void HandleDmapTaggedMetadata(RtspRequest request, RtspSessionState session, string? remoteIp)
    {
        if (!DmapTaggedMetadataParser.TryParse(request.BodyBytes, out var metadata, out var tagCount, out var error))
        {
            logger.Log("warning", LogStages.Playback, "now_playing_metadata_parse_failed", new Dictionary<string, object?>
            {
                ["bytes"] = request.BodyBytes.Length,
                ["message"] = error
            }, session.SessionId, remoteIp);
            return;
        }

        if (!HasMetadataFields(metadata))
        {
            logger.Log("information", LogStages.Playback, "now_playing_metadata_empty", new Dictionary<string, object?>
            {
                ["bytes"] = request.BodyBytes.Length,
                ["dmapTagCount"] = tagCount
            }, session.SessionId, remoteIp);
            return;
        }

        UpdateNowPlayingSink(sink => sink.UpdateMetadata(metadata), "metadata", session, remoteIp);
        logger.Log("information", LogStages.Playback, "now_playing_metadata", new Dictionary<string, object?>
        {
            ["title"] = metadata.Title,
            ["artist"] = metadata.Artist,
            ["album"] = metadata.Album,
            ["genre"] = metadata.Genre,
            ["composer"] = metadata.Composer,
            ["dmapTagCount"] = tagCount
        }, session.SessionId, remoteIp);
    }

    private void HandleArtworkParameter(RtspRequest request, string contentType, RtspSessionState session, string? remoteIp)
    {
        var artworkBytes = request.BodyBytes.ToArray();
        UpdateNowPlayingSink(sink => sink.UpdateArtwork(contentType, artworkBytes), "artwork", session, remoteIp);
        logger.Log("information", LogStages.Playback, "now_playing_artwork", new Dictionary<string, object?>
        {
            ["mimeType"] = contentType,
            ["bytes"] = artworkBytes.Length
        }, session.SessionId, remoteIp);
    }

    private static bool HasMetadataFields(NowPlayingMetadata metadata)
    {
        return !string.IsNullOrWhiteSpace(metadata.Title)
            || !string.IsNullOrWhiteSpace(metadata.Artist)
            || !string.IsNullOrWhiteSpace(metadata.Album)
            || !string.IsNullOrWhiteSpace(metadata.Genre)
            || !string.IsNullOrWhiteSpace(metadata.Composer);
    }

    private static string NormalizeContentType(string? contentType)
    {
        if (string.IsNullOrWhiteSpace(contentType))
        {
            return string.Empty;
        }

        var semicolon = contentType.IndexOf(';');
        var value = semicolon >= 0 ? contentType[..semicolon] : contentType;
        return value.Trim().ToLowerInvariant();
    }

    private static bool IsTextParameters(string contentType, string body)
    {
        return string.Equals(contentType, "text/parameters", StringComparison.Ordinal)
            || (contentType.Length == 0
                && (body.Contains("volume:", StringComparison.OrdinalIgnoreCase)
                    || body.Contains("progress:", StringComparison.OrdinalIgnoreCase)
                    || body.Contains("mute:", StringComparison.OrdinalIgnoreCase)
                    || body.Contains("muted:", StringComparison.OrdinalIgnoreCase)));
    }

    private static bool TryCreateVolume(IReadOnlyDictionary<string, string> parameters, out NowPlayingVolume volume)
    {
        double? volumeDb = null;
        bool? muted = null;

        if (parameters.TryGetValue("volume", out var volumeValue)
            && double.TryParse(volumeValue, NumberStyles.Float, CultureInfo.InvariantCulture, out var parsedVolume))
        {
            volumeDb = parsedVolume;
            if (parsedVolume <= -144.0)
            {
                muted = true;
            }
            else
            {
                muted = false;
            }
        }

        if (parameters.TryGetValue("mute", out var muteValue) && TryParseBooleanParameter(muteValue, out var parsedMute))
        {
            muted = parsedMute;
        }

        if (parameters.TryGetValue("muted", out var mutedValue) && TryParseBooleanParameter(mutedValue, out var parsedMuted))
        {
            muted = parsedMuted;
        }

        volume = new NowPlayingVolume(volumeDb, muted);
        return volumeDb.HasValue || muted.HasValue;
    }

    private static bool TryCreateProgress(
        IReadOnlyDictionary<string, string> parameters,
        RtspSessionState session,
        out NowPlayingProgress progress)
    {
        progress = new NowPlayingProgress(0, 0, 0, 44100);
        if (!parameters.TryGetValue("progress", out var progressValue))
        {
            return false;
        }

        var parts = progressValue.Split('/', StringSplitOptions.TrimEntries);
        if (parts.Length != 3
            || !long.TryParse(parts[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out var start)
            || !long.TryParse(parts[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out var current)
            || !long.TryParse(parts[2], NumberStyles.Integer, CultureInfo.InvariantCulture, out var end))
        {
            return false;
        }

        var sampleRate = session.AudioStream?.Format.SampleRate ?? 44100;
        progress = new NowPlayingProgress(start, current, end, sampleRate);
        return true;
    }

    private static bool TryParseBooleanParameter(string value, out bool result)
    {
        if (string.Equals(value, "1", StringComparison.OrdinalIgnoreCase)
            || string.Equals(value, "true", StringComparison.OrdinalIgnoreCase)
            || string.Equals(value, "yes", StringComparison.OrdinalIgnoreCase)
            || string.Equals(value, "on", StringComparison.OrdinalIgnoreCase))
        {
            result = true;
            return true;
        }

        if (string.Equals(value, "0", StringComparison.OrdinalIgnoreCase)
            || string.Equals(value, "false", StringComparison.OrdinalIgnoreCase)
            || string.Equals(value, "no", StringComparison.OrdinalIgnoreCase)
            || string.Equals(value, "off", StringComparison.OrdinalIgnoreCase))
        {
            result = false;
            return true;
        }

        result = false;
        return false;
    }

    private static double ConvertVolumeToLinearGain(NowPlayingVolume volume)
    {
        if (volume.Muted == true)
        {
            return 0.0;
        }

        if (!volume.Decibels.HasValue)
        {
            return 1.0;
        }

        return Math.Clamp(Math.Pow(10.0, volume.Decibels.Value / 20.0), 0.0, 1.0);
    }

    private void SetPlaybackVolume(double linearGain, bool muted, RtspSessionState session, string? remoteIp)
    {
        if (audioSink is null)
        {
            return;
        }

        try
        {
            audioSink.SetPlaybackVolume(linearGain, muted);
        }
        catch (Exception ex) when (ex is InvalidOperationException or ObjectDisposedException or ArgumentException)
        {
            logger.Log("warning", LogStages.Audio, "audio_playback_volume_set_failed", new Dictionary<string, object?>
            {
                ["sink"] = audioSink.Name,
                ["linearGain"] = linearGain,
                ["muted"] = muted,
                ["message"] = ex.Message
            }, session.SessionId, remoteIp);
        }
    }

    private void RetainPlaybackVolume(double linearGain, bool muted)
    {
        lock (playbackVolumeLock)
        {
            retainedPlaybackLinearGain = linearGain;
            retainedPlaybackMuted = muted;
            hasRetainedPlaybackVolume = true;
        }
    }

    private bool TryGetRetainedPlaybackVolume(out double linearGain, out bool muted)
    {
        lock (playbackVolumeLock)
        {
            linearGain = retainedPlaybackLinearGain;
            muted = retainedPlaybackMuted;
            return hasRetainedPlaybackVolume;
        }
    }

    private void ApplyRetainedPlaybackVolume(string reason, RtspSessionState session, string? remoteIp)
    {
        if (audioSink is null)
        {
            return;
        }

        if (!TryGetRetainedPlaybackVolume(out var linearGain, out var muted))
        {
            return;
        }

        SetPlaybackVolume(linearGain, muted, session, remoteIp);
        logger.Log("information", LogStages.Audio, "audio_playback_volume_applied", new Dictionary<string, object?>
        {
            ["sink"] = audioSink?.Name,
            ["reason"] = reason,
            ["linearGain"] = linearGain,
            ["muted"] = muted,
            ["retained"] = true
        }, session.SessionId, remoteIp);
    }

    private void UpdateNowPlayingSink(Action<INowPlayingSink> update, string updateKind, RtspSessionState session, string? remoteIp)
    {
        if (nowPlayingSink is null)
        {
            return;
        }

        try
        {
            update(nowPlayingSink);
        }
        catch (Exception ex) when (ex is InvalidOperationException or ObjectDisposedException or ArgumentException)
        {
            logger.Log("warning", LogStages.Playback, "now_playing_update_failed", new Dictionary<string, object?>
            {
                ["updateKind"] = updateKind,
                ["message"] = ex.Message
            }, session.SessionId, remoteIp);
        }
    }

    private RtspResponse HandleSetup(RtspRequest request, RtspSessionState session, string? remoteIp)
    {
        session.AllocatePorts();
        var clientTransport = request.GetHeader("Transport") ?? request.GetHeader("transport");

        logger.Log("information", LogStages.Rtsp, "setup_transport", new Dictionary<string, object?>
        {
            ["clientTransport"] = clientTransport,
            ["serverDataPort"] = session.DataPort,
            ["serverControlPort"] = session.ControlPort,
            ["serverTimingPort"] = session.TimingPort
        }, session.SessionId, remoteIp);

        ReplaceActiveSession(session, remoteIp);
        PublishDacpRemoteControl(session, remoteIp);
        session.StartRtpReceivers(logger, remoteIp, runtimeActivitySink);

        var transport = string.Create(
            System.Globalization.CultureInfo.InvariantCulture,
            $"RTP/AVP/UDP;unicast;mode=record;server_port={session.DataPort};control_port={session.ControlPort};timing_port={session.TimingPort}");

        return RtspResponse.Ok(new Dictionary<string, string>
        {
            ["Transport"] = transport,
            ["Session"] = session.SessionId
        });
    }

    private RtspResponse HandleRecord(RtspSessionState session, string? remoteIp)
    {
        if (IsActiveSession(session))
        {
            ResetAudioSink("record", session, remoteIp);
            ApplyRetainedPlaybackVolume("record", session, remoteIp);
        }

        return RtspResponse.Ok(new Dictionary<string, string> { ["Audio-Latency"] = "6174" });
    }

    private RtspResponse HandlePause(RtspSessionState session, string? remoteIp)
    {
        if (IsActiveSession(session))
        {
            ResetAudioSink("pause", session, remoteIp);
        }

        return RtspResponse.Ok();
    }

    private RtspResponse HandleFlush(RtspSessionState session, string? remoteIp)
    {
        if (IsActiveSession(session))
        {
            ResetAudioSink("flush", session, remoteIp);
            ApplyRetainedPlaybackVolume("flush", session, remoteIp);
        }

        return RtspResponse.Ok(new Dictionary<string, string> { ["RTP-Info"] = "rtptime=0" });
    }

    private RtspResponse HandleTeardown(RtspSessionState session, string? remoteIp, out bool closeAfterResponse)
    {
        if (IsActiveSession(session))
        {
            ResetAudioSink("teardown", session, remoteIp);
            ResetNowPlaying("teardown", session, remoteIp);
            ResetPlaybackVolume("teardown", session, remoteIp);
            ClearDacpRemoteControl("teardown", session, remoteIp);
        }

        closeAfterResponse = true;
        return RtspResponse.Ok(new Dictionary<string, string> { ["Connection"] = "close" });
    }

    private void ResetAudioSink(string reason, RtspSessionState session, string? remoteIp)
    {
        if (audioSink is null)
        {
            return;
        }

        try
        {
            audioSink.Reset();
            logger.Log("information", LogStages.Audio, "audio_playback_reset", new Dictionary<string, object?>
            {
                ["sink"] = audioSink.Name,
                ["reason"] = reason
            }, session.SessionId, remoteIp);
        }
        catch (Exception ex) when (ex is InvalidOperationException or ObjectDisposedException)
        {
            logger.Log("warning", LogStages.Audio, "audio_playback_reset_failed", new Dictionary<string, object?>
            {
                ["sink"] = audioSink.Name,
                ["reason"] = reason,
                ["message"] = ex.Message
            }, session.SessionId, remoteIp);
        }
    }

    private void ResetPlaybackVolume(string reason, RtspSessionState session, string? remoteIp)
    {
        if (audioSink is null)
        {
            return;
        }

        try
        {
            audioSink.SetPlaybackVolume(1.0, muted: false);
            logger.Log("information", LogStages.Audio, "audio_playback_volume_reset", new Dictionary<string, object?>
            {
                ["sink"] = audioSink.Name,
                ["reason"] = reason
            }, session.SessionId, remoteIp);
        }
        catch (Exception ex) when (ex is InvalidOperationException or ObjectDisposedException)
        {
            logger.Log("warning", LogStages.Audio, "audio_playback_volume_reset_failed", new Dictionary<string, object?>
            {
                ["sink"] = audioSink.Name,
                ["reason"] = reason,
                ["message"] = ex.Message
            }, session.SessionId, remoteIp);
        }
    }

    private void ResetNowPlaying(string reason, RtspSessionState session, string? remoteIp)
    {
        if (nowPlayingSink is null)
        {
            return;
        }

        try
        {
            nowPlayingSink.Reset();
            logger.Log("information", LogStages.Playback, "now_playing_reset", new Dictionary<string, object?>
            {
                ["reason"] = reason
            }, session.SessionId, remoteIp);
        }
        catch (Exception ex) when (ex is InvalidOperationException or ObjectDisposedException)
        {
            logger.Log("warning", LogStages.Playback, "now_playing_reset_failed", new Dictionary<string, object?>
            {
                ["reason"] = reason,
                ["message"] = ex.Message
            }, session.SessionId, remoteIp);
        }
    }

    private void ClearDacpRemoteControl(string reason, RtspSessionState session, string? remoteIp)
    {
        if (dacpRemoteControlSink is null)
        {
            return;
        }

        try
        {
            dacpRemoteControlSink.ClearSession(session.DacpRemoteControl, reason);
        }
        catch (Exception ex) when (ex is InvalidOperationException or ObjectDisposedException or ArgumentException)
        {
            logger.Log("warning", LogStages.Control, "dacp_remote_control_clear_failed", new Dictionary<string, object?>
            {
                ["reason"] = reason,
                ["message"] = ex.Message
            }, session.SessionId, remoteIp);
        }
    }
}
