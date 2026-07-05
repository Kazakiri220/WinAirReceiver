// SPDX-License-Identifier: GPL-3.0-or-later

using System.Net;
using System.Net.Sockets;
using WinAirReceiver.Audio;
using WinAirReceiver.Diagnostics;
using WinAirReceiver.Raop;
using WinAirReceiver.Sdp;

namespace WinAirReceiver.Rtsp;

public sealed class RtspServer
{
    private const string PublicMethods = "ANNOUNCE, SETUP, RECORD, PAUSE, FLUSH, TEARDOWN, OPTIONS, GET_PARAMETER, SET_PARAMETER, POST, GET";

    private readonly IPAddress localAddress;
    private readonly int port;
    private readonly IStructuredLogger logger;
    private readonly IAppleChallengeResponder? challengeResponder;
    private readonly IRaopAesKeyDecryptor? aesKeyDecryptor;
    private readonly IPcmAudioSink? audioSink;
    private readonly object activeSessionLock = new();
    private RtspSessionState? activeSession;

    public RtspServer(
        IPAddress localAddress,
        int port,
        IStructuredLogger logger,
        IAppleChallengeResponder? challengeResponder = null,
        IRaopAesKeyDecryptor? aesKeyDecryptor = null,
        IPcmAudioSink? audioSink = null)
    {
        this.localAddress = localAddress;
        this.port = port;
        this.logger = logger;
        this.challengeResponder = challengeResponder;
        this.aesKeyDecryptor = aesKeyDecryptor;
        this.audioSink = audioSink;
    }

    public async Task RunAsync(CancellationToken cancellationToken)
    {
        var listener = new TcpListener(localAddress, port);
        listener.Server.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, true);
        listener.Start();

        logger.Log("information", LogStages.Rtsp, "rtsp_listener_started", new Dictionary<string, object?>
        {
                ["address"] = localAddress.ToString(),
                ["port"] = port,
                ["appleChallengeResponder"] = challengeResponder is not null,
                ["raopAesKeyDecryptor"] = aesKeyDecryptor is not null,
                ["pcmAudioSink"] = audioSink?.Name
        });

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

                _ = Task.Run(() => HandleClientAsync(client, cancellationToken), CancellationToken.None);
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
        var remoteIp = remoteEndPoint?.Address.ToString();
        using (client)
        using (var stream = client.GetStream())
        using (var session = new RtspSessionState(localAddress, audioSink))
        {
            logger.Log("information", LogStages.Session, "client_connected", new Dictionary<string, object?>
            {
                ["remote"] = remoteEndPoint?.ToString()
            }, session.SessionId, remoteIp);

            ReplaceActiveSession(session, remoteIp);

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
                    ["contentLength"] = request.Body.Length,
                    ["headerNames"] = request.Headers.Keys.OrderBy(static h => h, StringComparer.OrdinalIgnoreCase).ToArray(),
                    ["hasAppleChallenge"] = request.GetHeader("Apple-Challenge") is not null
                }, session.SessionId, remoteIp);

                var response = HandleRequest(request, session, remoteIp, out closeAfterResponse);
                await RtspMessageWriter.WriteAsync(stream, request, response, cancellationToken).ConfigureAwait(false);

                logger.Log("information", LogStages.Rtsp, "rtsp_response", new Dictionary<string, object?>
                {
                    ["method"] = request.Method,
                    ["status"] = response.StatusCode,
                    ["reason"] = response.ReasonPhrase,
                    ["headerNames"] = response.Headers.Keys.OrderBy(static h => h, StringComparer.OrdinalIgnoreCase).ToArray(),
                    ["hasAppleResponse"] = response.Headers.ContainsKey("Apple-Response")
                }, session.SessionId, remoteIp);
            }

            if (!closeAfterResponse)
            {
                ResetAudioSink("disconnect", session, remoteIp);
            }

            logger.Log("information", LogStages.Session, "client_disconnected", sessionId: session.SessionId, remoteIp: remoteIp);
            ClearActiveSession(session);
        }
    }

    private void ReplaceActiveSession(RtspSessionState session, string? remoteIp)
    {
        lock (activeSessionLock)
        {
            if (activeSession is not null)
            {
                logger.Log("information", LogStages.Session, "active_session_replaced", new Dictionary<string, object?>
                {
                    ["oldSessionId"] = activeSession.SessionId,
                    ["newSessionId"] = session.SessionId
                }, session.SessionId, remoteIp);
                ResetAudioSink("session_replaced", activeSession, remoteIp);
                activeSession.Dispose();
            }

            activeSession = session;
        }
    }

    private void ClearActiveSession(RtspSessionState session)
    {
        lock (activeSessionLock)
        {
            if (ReferenceEquals(activeSession, session))
            {
                activeSession = null;
            }
        }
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
            "SET_PARAMETER" => RtspResponse.Ok(),
            _ => RtspResponse.NotImplemented()
        };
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
                    var response = challengeResponder.CreateResponse(challenge);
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
        if (!string.IsNullOrWhiteSpace(aesIvValue))
        {
            aesIv = RaopBase64.Decode(aesIvValue);
        }

        var rsaAesKeyValue = sdp.GetAttribute("rsaaeskey");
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
        else
        {
            configurationWarning = "missing_rsaaeskey";
        }

        var audioStream = new RaopAudioStreamContext(audioFormat, aesKey, aesIv);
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
            ["decryptReady"] = audioStream.CanDecrypt,
            ["decryptUnavailableReason"] = audioStream.DecryptUnavailableReason,
            ["configurationWarning"] = configurationWarning
        }, session.SessionId, remoteIp);

        return audioStream;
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

        session.StartRtpReceivers(logger, remoteIp);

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
        ResetAudioSink("record", session, remoteIp);
        return RtspResponse.Ok(new Dictionary<string, string> { ["Audio-Latency"] = "6174" });
    }

    private RtspResponse HandlePause(RtspSessionState session, string? remoteIp)
    {
        ResetAudioSink("pause", session, remoteIp);
        return RtspResponse.Ok();
    }

    private RtspResponse HandleFlush(RtspSessionState session, string? remoteIp)
    {
        ResetAudioSink("flush", session, remoteIp);
        return RtspResponse.Ok(new Dictionary<string, string> { ["RTP-Info"] = "rtptime=0" });
    }

    private RtspResponse HandleTeardown(RtspSessionState session, string? remoteIp, out bool closeAfterResponse)
    {
        ResetAudioSink("teardown", session, remoteIp);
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
}
