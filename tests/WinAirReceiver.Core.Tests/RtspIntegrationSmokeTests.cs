// SPDX-License-Identifier: GPL-3.0-or-later

using System.Buffers.Binary;
using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using WinAirReceiver.Alac;
using WinAirReceiver.Audio;
using WinAirReceiver.Control;
using WinAirReceiver.Diagnostics;
using WinAirReceiver.Playback;
using WinAirReceiver.Raop;
using WinAirReceiver.Rtsp;
using WinAirReceiver.Sender;

namespace WinAirReceiver.Core.Tests;

public static class RtspIntegrationSmokeTests
{
    public static async Task<bool> ClosesOverflowConnectionWhenRtspCapIsExceededAsync()
    {
        var port = GetFreeTcpPort();
        var logger = new TestStructuredLogger();
        var server = new RtspServer(IPAddress.Loopback, port, logger, maxConcurrentClients: 1);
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
                static e => e.Event == "rtsp_connection_cap_exceeded"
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

    public static async Task<bool> HandlesOptionsSetupAndTeardownAsync()
    {
        var port = GetFreeTcpPort();
        var logger = new TestStructuredLogger();
        var server = new RtspServer(IPAddress.Loopback, port, logger);
        using var cancellation = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var serverTask = server.RunAsync(cancellation.Token);

        try
        {
            await WaitForPortAsync(port, cancellation.Token).ConfigureAwait(false);

            using var client = new TcpClient();
            await client.ConnectAsync(IPAddress.Loopback, port, cancellation.Token).ConfigureAwait(false);
            await using var stream = client.GetStream();

            var options = await SendRequestAsync(stream, "OPTIONS * RTSP/1.0\r\nCSeq: 1\r\n\r\n", cancellation.Token).ConfigureAwait(false);
            var setup = await SendRequestAsync(stream, "SETUP rtsp://127.0.0.1/stream RTSP/1.0\r\nCSeq: 2\r\nTransport: RTP/AVP/UDP;unicast;mode=record;control_port=6001;timing_port=6002\r\n\r\n", cancellation.Token).ConfigureAwait(false);
            var teardown = await SendRequestAsync(stream, "TEARDOWN rtsp://127.0.0.1/stream RTSP/1.0\r\nCSeq: 3\r\n\r\n", cancellation.Token).ConfigureAwait(false);

            cancellation.Cancel();

            return options.Contains("RTSP/1.0 200 OK", StringComparison.Ordinal)
                && options.Contains("Public:", StringComparison.OrdinalIgnoreCase)
                && setup.Contains("Transport:", StringComparison.OrdinalIgnoreCase)
                && setup.Contains("Session:", StringComparison.OrdinalIgnoreCase)
                && teardown.Contains("Connection: close", StringComparison.OrdinalIgnoreCase)
                && logger.Events.Any(static e => e.Event == "rtsp_request" && Equals(e.Details.GetValueOrDefault("method"), "SETUP"));
        }
        finally
        {
            cancellation.Cancel();
            await IgnoreExpectedShutdownAsync(serverTask).ConfigureAwait(false);
        }
    }

    public static async Task<bool> HandlesAppleChallengeResponseAsync()
    {
        var port = GetFreeTcpPort();
        var logger = new TestStructuredLogger();
        var server = new RtspServer(IPAddress.Loopback, port, logger, new FixedChallengeResponder("signed-response"));
        using var cancellation = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var serverTask = server.RunAsync(cancellation.Token);

        try
        {
            await WaitForPortAsync(port, cancellation.Token).ConfigureAwait(false);

            using var client = new TcpClient();
            await client.ConnectAsync(IPAddress.Loopback, port, cancellation.Token).ConfigureAwait(false);
            await using var stream = client.GetStream();

            var response = await SendRequestAsync(stream, "OPTIONS * RTSP/1.0\r\nCSeq: 1\r\nApple-Challenge: AQIDBA\r\n\r\n", cancellation.Token).ConfigureAwait(false);
            cancellation.Cancel();

            return response.Contains("RTSP/1.0 200 OK", StringComparison.Ordinal)
                && response.Contains("Apple-Response: signed-response", StringComparison.OrdinalIgnoreCase)
                && response.Contains("Server: AirTunes/105.1", StringComparison.OrdinalIgnoreCase)
                && logger.Events.Any(static e => e.Event == "apple_challenge_response_created")
                && logger.Events.Any(static e => e.Event == "rtsp_response" && Equals(e.Details.GetValueOrDefault("hasAppleResponse"), true));
        }
        finally
        {
            cancellation.Cancel();
            await IgnoreExpectedShutdownAsync(serverTask).ConfigureAwait(false);
        }
    }

    public static async Task<bool> UsesAcceptedLocalAddressForAppleChallengeWhenListeningOnAnyAsync()
    {
        var port = GetFreeTcpPort();
        var logger = new TestStructuredLogger();
        var responder = new RecordingChallengeResponder("signed-response");
        var server = new RtspServer(IPAddress.Any, port, logger, responder);
        using var cancellation = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var serverTask = server.RunAsync(cancellation.Token);

        try
        {
            await WaitForPortAsync(port, cancellation.Token).ConfigureAwait(false);

            using var client = new TcpClient();
            await client.ConnectAsync(IPAddress.Loopback, port, cancellation.Token).ConfigureAwait(false);
            await using var stream = client.GetStream();

            var response = await SendRequestAsync(stream, "OPTIONS * RTSP/1.0\r\nCSeq: 1\r\nApple-Challenge: AQIDBA\r\n\r\n", cancellation.Token).ConfigureAwait(false);
            cancellation.Cancel();

            return response.Contains("Apple-Response: signed-response", StringComparison.OrdinalIgnoreCase)
                && responder.LastLocalAddress is not null
                && responder.LastLocalAddress.Equals(IPAddress.Loopback)
                && logger.Events.Any(static e => e.Event == "client_connected"
                    && Equals(e.Details.GetValueOrDefault("localAddress"), IPAddress.Loopback.ToString()));
        }
        finally
        {
            cancellation.Cancel();
            await IgnoreExpectedShutdownAsync(serverTask).ConfigureAwait(false);
        }
    }

    public static async Task<bool> ChallengesUnauthorizedRequestsWhenAirPlayPasswordIsEnabledAsync()
    {
        var port = GetFreeTcpPort();
        var logger = new TestStructuredLogger();
        const string password = "test-password";
        var server = new RtspServer(
            IPAddress.Loopback,
            port,
            logger,
            requestAuthenticator: new RtspDigestAuthenticator(password));
        using var cancellation = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var serverTask = server.RunAsync(cancellation.Token);

        try
        {
            await WaitForPortAsync(port, cancellation.Token).ConfigureAwait(false);

            using var client = new TcpClient();
            await client.ConnectAsync(IPAddress.Loopback, port, cancellation.Token).ConfigureAwait(false);
            await using var stream = client.GetStream();

            var options = await SendRequestAsync(stream, "OPTIONS * RTSP/1.0\r\nCSeq: 1\r\n\r\n", cancellation.Token).ConfigureAwait(false);
            cancellation.Cancel();

            return options.Contains("RTSP/1.0 401 Unauthorized", StringComparison.Ordinal)
                && options.Contains("WWW-Authenticate: Digest realm=\"raop\"", StringComparison.OrdinalIgnoreCase)
                && logger.Events.Any(static e => e.Event == "rtsp_authentication_challenge"
                    && Equals(e.Details.GetValueOrDefault("reason"), "missing_authorization"))
                && !logger.Events.Any(static e => e.Event == "raop_audio_stream_configured")
                && !LogContainsText(logger, password);
        }
        finally
        {
            cancellation.Cancel();
            await IgnoreExpectedShutdownAsync(serverTask).ConfigureAwait(false);
        }
    }

    public static async Task<bool> AuthenticatesDigestAndAllowsSessionAsync()
    {
        var port = GetFreeTcpPort();
        var logger = new TestStructuredLogger();
        const string password = "digest-password";
        const string username = "iTunes";
        var server = new RtspServer(
            IPAddress.Loopback,
            port,
            logger,
            requestAuthenticator: new RtspDigestAuthenticator(password));
        using var cancellation = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var serverTask = server.RunAsync(cancellation.Token);

        try
        {
            await WaitForPortAsync(port, cancellation.Token).ConfigureAwait(false);

            using var client = new TcpClient();
            await client.ConnectAsync(IPAddress.Loopback, port, cancellation.Token).ConfigureAwait(false);
            await using var stream = client.GetStream();

            var challenge = await SendRequestAsync(stream, "OPTIONS * RTSP/1.0\r\nCSeq: 1\r\n\r\n", cancellation.Token).ConfigureAwait(false);
            if (!challenge.Contains("RTSP/1.0 401 Unauthorized", StringComparison.Ordinal)
                || !TryGetAuthenticateParameter(challenge, "nonce", out var nonce))
            {
                return false;
            }

            var optionsAuthorization = CreateDigestAuthorization(username, password, "OPTIONS", "*", "raop", nonce);
            var authorizedOptions = await SendRequestAsync(
                stream,
                $"OPTIONS * RTSP/1.0\r\nCSeq: 2\r\nAuthorization: {optionsAuthorization}\r\n\r\n",
                cancellation.Token).ConfigureAwait(false);
            var announce = await SendRequestAsync(stream, CreateAnnounceRequest(3), cancellation.Token).ConfigureAwait(false);
            var setup = await SendSetupAsync(stream, 4, cancellation.Token).ConfigureAwait(false);
            cancellation.Cancel();

            return IsOk(authorizedOptions)
                && IsOk(announce)
                && IsOk(setup)
                && logger.Events.Any(static e => e.Event == "rtsp_authentication_succeeded"
                    && Equals(e.Details.GetValueOrDefault("method"), "OPTIONS"))
                && logger.Events.Any(static e => e.Event == "raop_audio_stream_configured")
                && logger.Events.Any(static e => e.Event == "rtp_udp_receivers_started")
                && !LogContainsText(logger, password)
                && !LogContainsText(logger, nonce)
                && !LogContainsText(logger, optionsAuthorization)
                && !LogContainsText(logger, ExtractDigestParameter(optionsAuthorization, "response"));
        }
        finally
        {
            cancellation.Cancel();
            await IgnoreExpectedShutdownAsync(serverTask).ConfigureAwait(false);
        }
    }

    public static async Task<bool> RejectsWrongPasswordAndKeepsChallengingAsync()
    {
        var port = GetFreeTcpPort();
        var logger = new TestStructuredLogger();
        const string password = "digest-password";
        const string username = "iTunes";
        var server = new RtspServer(
            IPAddress.Loopback,
            port,
            logger,
            requestAuthenticator: new RtspDigestAuthenticator(password));
        using var cancellation = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var serverTask = server.RunAsync(cancellation.Token);

        try
        {
            await WaitForPortAsync(port, cancellation.Token).ConfigureAwait(false);

            using var client = new TcpClient();
            await client.ConnectAsync(IPAddress.Loopback, port, cancellation.Token).ConfigureAwait(false);
            await using var stream = client.GetStream();

            var challenge = await SendRequestAsync(stream, "OPTIONS * RTSP/1.0\r\nCSeq: 1\r\n\r\n", cancellation.Token).ConfigureAwait(false);
            if (!challenge.Contains("RTSP/1.0 401 Unauthorized", StringComparison.Ordinal)
                || !TryGetAuthenticateParameter(challenge, "nonce", out var nonce))
            {
                return false;
            }

            var wrongAuthorization = CreateDigestAuthorization(username, "not-the-password", "OPTIONS", "*", "raop", nonce);
            var rejectedOptions = await SendRequestAsync(
                stream,
                $"OPTIONS * RTSP/1.0\r\nCSeq: 2\r\nAuthorization: {wrongAuthorization}\r\n\r\n",
                cancellation.Token).ConfigureAwait(false);
            var rejectedAnnounce = await SendRequestAsync(
                stream,
                CreateAnnounceRequest(3, authorizationHeader: wrongAuthorization),
                cancellation.Token).ConfigureAwait(false);
            cancellation.Cancel();

            return rejectedOptions.Contains("RTSP/1.0 401 Unauthorized", StringComparison.Ordinal)
                && rejectedOptions.Contains("WWW-Authenticate:", StringComparison.OrdinalIgnoreCase)
                && rejectedAnnounce.Contains("RTSP/1.0 401 Unauthorized", StringComparison.Ordinal)
                && !logger.Events.Any(static e => e.Event == "rtsp_authentication_succeeded")
                && !logger.Events.Any(static e => e.Event == "raop_audio_stream_configured")
                && logger.Events.Any(static e => e.Event == "rtsp_authentication_challenge"
                    && Equals(e.Details.GetValueOrDefault("reason"), "digest_response_mismatch"))
                && !LogContainsText(logger, password)
                && !LogContainsText(logger, "not-the-password")
                && !LogContainsText(logger, nonce);
        }
        finally
        {
            cancellation.Cancel();
            await IgnoreExpectedShutdownAsync(serverTask).ConfigureAwait(false);
        }
    }

    public static async Task<bool> ConfiguresRaopAudioStreamFromAnnounceAsync()
    {
        var port = GetFreeTcpPort();
        var logger = new TestStructuredLogger();
        var server = new RtspServer(IPAddress.Loopback, port, logger);
        using var cancellation = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var serverTask = server.RunAsync(cancellation.Token);

        try
        {
            await WaitForPortAsync(port, cancellation.Token).ConfigureAwait(false);

            using var client = new TcpClient();
            await client.ConnectAsync(IPAddress.Loopback, port, cancellation.Token).ConfigureAwait(false);
            await using var stream = client.GetStream();

            var announce = CreateAnnounceRequest(1);
            var response = await SendRequestAsync(stream, announce, cancellation.Token).ConfigureAwait(false);
            cancellation.Cancel();

            return response.Contains("RTSP/1.0 200 OK", StringComparison.Ordinal)
                && logger.Events.Any(static e => e.Event == "raop_audio_stream_configured"
                    && Equals(e.Details.GetValueOrDefault("payloadType"), 96)
                    && Equals(e.Details.GetValueOrDefault("sampleRate"), 44100)
                    && Equals(e.Details.GetValueOrDefault("sampleSize"), 16)
                    && Equals(e.Details.GetValueOrDefault("channels"), 2)
                    && Equals(e.Details.GetValueOrDefault("aesIvBytes"), 16)
                    && Equals(e.Details.GetValueOrDefault("rsaEncryptedAesKeyBytes"), 3)
                    && Equals(e.Details.GetValueOrDefault("decryptReady"), false));
        }
        finally
        {
            cancellation.Cancel();
            await IgnoreExpectedShutdownAsync(serverTask).ConfigureAwait(false);
        }
    }

    public static async Task<bool> ReceivesRtpUdpPacketsAfterSetupAsync()
    {
        var port = GetFreeTcpPort();
        var logger = new TestStructuredLogger();
        var server = new RtspServer(IPAddress.Loopback, port, logger);
        using var cancellation = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var serverTask = server.RunAsync(cancellation.Token);

        try
        {
            await WaitForPortAsync(port, cancellation.Token).ConfigureAwait(false);

            using var client = new TcpClient();
            await client.ConnectAsync(IPAddress.Loopback, port, cancellation.Token).ConfigureAwait(false);
            await using var stream = client.GetStream();

            await SendRequestAsync(stream, "OPTIONS * RTSP/1.0\r\nCSeq: 1\r\n\r\n", cancellation.Token).ConfigureAwait(false);
            var setup = await SendRequestAsync(stream, "SETUP rtsp://127.0.0.1/stream RTSP/1.0\r\nCSeq: 2\r\nTransport: RTP/AVP/UDP;unicast;mode=record;control_port=6001;timing_port=6002\r\n\r\n", cancellation.Token).ConfigureAwait(false);
            await SendRequestAsync(stream, "RECORD rtsp://127.0.0.1/stream RTSP/1.0\r\nCSeq: 3\r\nSession: test\r\n\r\n", cancellation.Token).ConfigureAwait(false);

            var serverDataPort = ParseTransportPort(setup, "server_port");
            using var udp = new UdpClient(new IPEndPoint(IPAddress.Loopback, 0));
            var packet = CreateRtpPacket();
            await udp.SendAsync(packet, new IPEndPoint(IPAddress.Loopback, serverDataPort), cancellation.Token).ConfigureAwait(false);

            var received = await WaitForLogEventAsync(
                logger,
                static e => e.Event == "rtp_udp_packet"
                    && Equals(e.Details.GetValueOrDefault("channel"), "data")
                    && Equals(e.Details.GetValueOrDefault("rtpHeaderValid"), true)
                    && Equals(e.Details.GetValueOrDefault("rtpSequenceNumber"), (ushort)0x1234),
                cancellation.Token).ConfigureAwait(false);

            cancellation.Cancel();
            return received;
        }
        finally
        {
            cancellation.Cancel();
            await IgnoreExpectedShutdownAsync(serverTask).ConfigureAwait(false);
        }
    }

    public static async Task<bool> RecordsRtpPipelinePacketLossAndDecodeMetricsAsync()
    {
        var port = GetFreeTcpPort();
        var logger = new TestStructuredLogger();
        var metrics = new PipelineMetricsRecorder();
        var server = new RtspServer(IPAddress.Loopback, port, logger, pipelineMetricsSink: metrics);
        using var cancellation = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var serverTask = server.RunAsync(cancellation.Token);

        try
        {
            await WaitForPortAsync(port, cancellation.Token).ConfigureAwait(false);

            using var client = new TcpClient();
            await client.ConnectAsync(IPAddress.Loopback, port, cancellation.Token).ConfigureAwait(false);
            await using var stream = client.GetStream();

            var announce = await SendRequestAsync(stream, CreateAnnounceRequest(1), cancellation.Token).ConfigureAwait(false);
            var setup = await SendSetupAsync(stream, 2, cancellation.Token).ConfigureAwait(false);
            await SendRequestAsync(stream, "RECORD rtsp://127.0.0.1/stream RTSP/1.0\r\nCSeq: 3\r\nSession: test\r\n\r\n", cancellation.Token).ConfigureAwait(false);

            var serverDataPort = ParseTransportPort(setup, "server_port");
            using var udp = new UdpClient(new IPEndPoint(IPAddress.Loopback, 0));
            await udp.SendAsync(CreateRtpPacket([0x00, 0x01, 0x02, 0x03], sequenceNumber: 0xfffe, timestamp: 1000), new IPEndPoint(IPAddress.Loopback, serverDataPort), cancellation.Token).ConfigureAwait(false);
            await udp.SendAsync(CreateRtpPacket([0x00, 0x01, 0x02, 0x03], sequenceNumber: 0x0000, timestamp: 1352), new IPEndPoint(IPAddress.Loopback, serverDataPort), cancellation.Token).ConfigureAwait(false);

            var recorded = await WaitForConditionAsync(
                () =>
                {
                    var snapshot = metrics.Capture(DateTimeOffset.UtcNow);
                    return snapshot.PacketsReceived == 2
                        && snapshot.PacketsLost == 1
                        && snapshot.DecodeErrors == 2
                        && snapshot.JitterMilliseconds.HasValue;
                },
                cancellation.Token).ConfigureAwait(false);

            cancellation.Cancel();
            return IsOk(announce) && IsOk(setup) && recorded;
        }
        finally
        {
            cancellation.Cancel();
            await IgnoreExpectedShutdownAsync(serverTask).ConfigureAwait(false);
        }
    }

    public static async Task<bool> RecordsRtpPipelineBufferAndUnderrunMetricsAsync()
    {
        var port = GetFreeTcpPort();
        var logger = new TestStructuredLogger();
        var metrics = new PipelineMetricsRecorder();
        var sink = new DroppingPcmAudioSink();
        var aesKey = Hex("00112233445566778899aabbccddeeff");
        var aesIv = Hex("0102030405060708090a0b0c0d0e0f10");
        var server = new RtspServer(
            IPAddress.Loopback,
            port,
            logger,
            aesKeyDecryptor: new FixedAesKeyDecryptor(aesKey),
            audioSink: sink,
            pipelineMetricsSink: metrics);
        using var cancellation = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var serverTask = server.RunAsync(cancellation.Token);

        try
        {
            await WaitForPortAsync(port, cancellation.Token).ConfigureAwait(false);

            using var client = new TcpClient();
            await client.ConnectAsync(IPAddress.Loopback, port, cancellation.Token).ConfigureAwait(false);
            await using var stream = client.GetStream();

            var announce = await SendRequestAsync(
                stream,
                CreateAnnounceRequest(1, Convert.ToBase64String(aesIv), Convert.ToBase64String([0x01, 0x02, 0x03])),
                cancellation.Token).ConfigureAwait(false);
            var setup = await SendSetupAsync(stream, 2, cancellation.Token).ConfigureAwait(false);
            await SendRequestAsync(stream, "RECORD rtsp://127.0.0.1/stream RTSP/1.0\r\nCSeq: 3\r\nSession: test\r\n\r\n", cancellation.Token).ConfigureAwait(false);

            var payload = EncryptRaopPayload(AlacTestFrames.CreateUncompressedStereoFrame((100, -100), (200, -200)), aesKey, aesIv);
            var serverDataPort = ParseTransportPort(setup, "server_port");
            using var udp = new UdpClient(new IPEndPoint(IPAddress.Loopback, 0));
            await udp.SendAsync(CreateRtpPacket(payload), new IPEndPoint(IPAddress.Loopback, serverDataPort), cancellation.Token).ConfigureAwait(false);

            var recorded = await WaitForConditionAsync(
                () =>
                {
                    var snapshot = metrics.Capture(DateTimeOffset.UtcNow);
                    return snapshot.PacketsReceived == 1
                        && snapshot.BufferOccupancyFrames == DroppingPcmAudioSink.PaddingFrames
                        && snapshot.Underruns == 1
                        && snapshot.DecodeErrors == 0;
                },
                cancellation.Token).ConfigureAwait(false);

            cancellation.Cancel();
            return IsOk(announce) && IsOk(setup) && recorded;
        }
        finally
        {
            cancellation.Cancel();
            await IgnoreExpectedShutdownAsync(serverTask).ConfigureAwait(false);
            sink.Dispose();
        }
    }

    public static async Task<bool> SendsByteEqualPcmThroughSelfTargetSenderAsync()
    {
        const int packetCount = 251;
        const int framesPerPacket = 352;
        const int channelCount = 2;
        var port = GetFreeTcpPort();
        var logger = new TestStructuredLogger();
        var metrics = new PipelineMetricsRecorder();
        var sink = new AggregatingPcmAudioSink(paddingFrames: 6174);
        var server = new RtspServer(
            IPAddress.Loopback,
            port,
            logger,
            audioSink: sink,
            pipelineMetricsSink: metrics);
        using var cancellation = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        var serverTask = server.RunAsync(cancellation.Token);

        try
        {
            await WaitForPortAsync(port, cancellation.Token).ConfigureAwait(false);
            await using var sender = new RaopSenderClient(
                new RaopSenderTarget(IPAddress.Loopback, port),
                logger);
            await sender.ConnectAsync(cancellation.Token).ConfigureAwait(false);

            var pcm = new byte[packetCount * framesPerPacket * channelCount * sizeof(short)];
            for (var frame = 0; frame < packetCount * framesPerPacket; frame++)
            {
                var left = checked((short)((frame % 20_000) - 10_000));
                var right = checked((short)-left);
                var offset = frame * channelCount * sizeof(short);
                BinaryPrimitives.WriteInt16LittleEndian(pcm.AsSpan(offset, sizeof(short)), left);
                BinaryPrimitives.WriteInt16LittleEndian(pcm.AsSpan(offset + sizeof(short), sizeof(short)), right);
            }

            await sender.SendPcmAsync(pcm, cancellation.Token).ConfigureAwait(false);
            var received = await WaitForConditionAsync(
                () => sink.TotalBytes >= pcm.Length,
                cancellation.Token).ConfigureAwait(false);
            var receivedPcm = sink.GetPcmBytes();
            var snapshot = metrics.Capture(DateTimeOffset.UtcNow);
            var sessionLatency = sender.Session?.AudioLatencyFrames;
            await sender.StopAsync(cancellation.Token).ConfigureAwait(false);
            cancellation.Cancel();

            return received
                && sessionLatency == 6174
                && receivedPcm.SequenceEqual(pcm)
                && snapshot.PacketsReceived == packetCount
                && snapshot.PacketsLost == 0
                && snapshot.DecodeErrors == 0
                && snapshot.Underruns == 0
                && snapshot.BufferOccupancyFrames == 6174;
        }
        finally
        {
            cancellation.Cancel();
            await IgnoreExpectedShutdownAsync(serverTask).ConfigureAwait(false);
            sink.Dispose();
        }
    }

    public static async Task<bool> SendsEncryptedPcmThroughSelfTargetSenderAsync()
    {
        const int frameCount = 352;
        var port = GetFreeTcpPort();
        var logger = new TestStructuredLogger();
        var metrics = new PipelineMetricsRecorder();
        var sink = new AggregatingPcmAudioSink(paddingFrames: 6174);
        var keyLoad = RaopPrivateKeyLoader.LoadConfiguredOrBundledKeyBlob(configuredPath: null);
        using var aesKeyDecryptor = new BcryptRaopAesKeyDecryptor(keyLoad.KeyBlob);
        var server = new RtspServer(
            IPAddress.Loopback,
            port,
            logger,
            aesKeyDecryptor: aesKeyDecryptor,
            audioSink: sink,
            pipelineMetricsSink: metrics);
        using var cancellation = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var serverTask = server.RunAsync(cancellation.Token);

        try
        {
            await WaitForPortAsync(port, cancellation.Token).ConfigureAwait(false);
            await using var sender = new RaopSenderClient(
                new RaopSenderTarget(IPAddress.Loopback, port),
                logger,
                options: new RaopSenderClientOptions(EncryptAudio: true));
            await sender.ConnectAsync(cancellation.Token).ConfigureAwait(false);

            var pcm = new byte[frameCount * 2 * sizeof(short)];
            for (var frame = 0; frame < frameCount; frame++)
            {
                var offset = frame * 2 * sizeof(short);
                BinaryPrimitives.WriteInt16LittleEndian(pcm.AsSpan(offset, sizeof(short)), checked((short)frame));
                BinaryPrimitives.WriteInt16LittleEndian(pcm.AsSpan(offset + sizeof(short), sizeof(short)), checked((short)-frame));
            }

            await sender.SendPcmAsync(pcm, cancellation.Token).ConfigureAwait(false);
            var received = await WaitForConditionAsync(() => sink.TotalBytes >= pcm.Length, cancellation.Token).ConfigureAwait(false);
            var receivedPcm = sink.GetPcmBytes();
            var snapshot = metrics.Capture(DateTimeOffset.UtcNow);
            var encryptionEnabled = sender.Session?.EncryptionEnabled == true;
            await sender.StopAsync(cancellation.Token).ConfigureAwait(false);
            cancellation.Cancel();

            return received
                && encryptionEnabled
                && receivedPcm.SequenceEqual(pcm)
                && snapshot.PacketsReceived == 1
                && snapshot.DecodeErrors == 0
                && snapshot.Underruns == 0
                && logger.Events.Any(static e => e.Event == "raop_audio_stream_configured"
                    && Equals(e.Details.GetValueOrDefault("encryptionEnabled"), true)
                    && Equals(e.Details.GetValueOrDefault("decryptReady"), true));
        }
        finally
        {
            cancellation.Cancel();
            await IgnoreExpectedShutdownAsync(serverTask).ConfigureAwait(false);
            sink.Dispose();
        }
    }

    public static async Task<bool> ReleasesSenderResourcesWhenTeardownTargetDoesNotRespondAsync()
    {
        var port = GetFreeTcpPort();
        var logger = new TestStructuredLogger();
        using var listener = new TcpListener(IPAddress.Loopback, port);
        listener.Start();
        using var cancellation = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var targetTask = RunSilentTeardownTargetAsync(listener, cancellation.Token);

        try
        {
            await using var sender = new RaopSenderClient(
                new RaopSenderTarget(IPAddress.Loopback, port),
                logger);
            await sender.ConnectAsync(cancellation.Token).ConfigureAwait(false);

            using var teardownCancellation = new CancellationTokenSource(TimeSpan.FromMilliseconds(250));
            var stopwatch = Stopwatch.StartNew();
            await sender.StopAsync(teardownCancellation.Token).ConfigureAwait(false);

            return stopwatch.Elapsed < TimeSpan.FromSeconds(3)
                && sender.Session is null;
        }
        finally
        {
            cancellation.Cancel();
            listener.Stop();
            await IgnoreExpectedShutdownAsync(targetTask).ConfigureAwait(false);
        }
    }

    public static async Task<bool> HandlesIpv6LoopbackSetupAndRtpUdpAsync()
    {
        if (!Socket.OSSupportsIPv6 || !await CanConnectIpv6LoopbackAsync().ConfigureAwait(false))
        {
            return true;
        }

        var localAddress = IPAddress.IPv6Loopback;
        var port = GetFreeTcpPort(localAddress);
        var logger = new TestStructuredLogger();
        var server = new RtspServer(localAddress, port, logger);
        using var cancellation = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var serverTask = server.RunAsync(cancellation.Token);

        try
        {
            await WaitForPortAsync(localAddress, port, cancellation.Token).ConfigureAwait(false);

            using var client = new TcpClient(localAddress.AddressFamily);
            await client.ConnectAsync(localAddress, port, cancellation.Token).ConfigureAwait(false);
            await using var stream = client.GetStream();

            var options = await SendRequestAsync(stream, "OPTIONS * RTSP/1.0\r\nCSeq: 1\r\n\r\n", cancellation.Token).ConfigureAwait(false);
            var setup = await SendRequestAsync(stream, "SETUP rtsp://[::1]/stream RTSP/1.0\r\nCSeq: 2\r\nTransport: RTP/AVP/UDP;unicast;mode=record;control_port=6001;timing_port=6002\r\n\r\n", cancellation.Token).ConfigureAwait(false);
            await SendRequestAsync(stream, "RECORD rtsp://[::1]/stream RTSP/1.0\r\nCSeq: 3\r\nSession: test\r\n\r\n", cancellation.Token).ConfigureAwait(false);

            var serverDataPort = ParseTransportPort(setup, "server_port");
            using var udp = new UdpClient(new IPEndPoint(localAddress, 0));
            await udp.SendAsync(CreateRtpPacket(), new IPEndPoint(localAddress, serverDataPort), cancellation.Token).ConfigureAwait(false);

            var received = await WaitForLogEventAsync(
                logger,
                static e => e.Event == "rtp_udp_packet"
                    && Equals(e.Details.GetValueOrDefault("channel"), "data")
                    && Equals(e.Details.GetValueOrDefault("rtpHeaderValid"), true),
                cancellation.Token).ConfigureAwait(false);

            cancellation.Cancel();
            return IsOk(options)
                && IsOk(setup)
                && received
                && logger.Events.Any(static e => e.Event == "rtsp_listener_started"
                    && Equals(e.Details.GetValueOrDefault("addressFamily"), AddressFamily.InterNetworkV6.ToString()));
        }
        finally
        {
            cancellation.Cancel();
            await IgnoreExpectedShutdownAsync(serverTask).ConfigureAwait(false);
        }
    }

    public static async Task<bool> LogsPcmDiagnosticsFromRtpDataAsync()
    {
        var port = GetFreeTcpPort();
        var logger = new TestStructuredLogger();
        var aesKey = Hex("00112233445566778899aabbccddeeff");
        var aesIv = Hex("0102030405060708090a0b0c0d0e0f10");
        var server = new RtspServer(IPAddress.Loopback, port, logger, aesKeyDecryptor: new FixedAesKeyDecryptor(aesKey));
        using var cancellation = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var serverTask = server.RunAsync(cancellation.Token);

        try
        {
            await WaitForPortAsync(port, cancellation.Token).ConfigureAwait(false);

            using var client = new TcpClient();
            await client.ConnectAsync(IPAddress.Loopback, port, cancellation.Token).ConfigureAwait(false);
            await using var stream = client.GetStream();

            await SendRequestAsync(
                stream,
                CreateAnnounceRequest(1, Convert.ToBase64String(aesIv), Convert.ToBase64String([0x01, 0x02, 0x03])),
                cancellation.Token).ConfigureAwait(false);
            var setup = await SendRequestAsync(stream, "SETUP rtsp://127.0.0.1/stream RTSP/1.0\r\nCSeq: 2\r\nTransport: RTP/AVP/UDP;unicast;mode=record;control_port=6001;timing_port=6002\r\n\r\n", cancellation.Token).ConfigureAwait(false);
            await SendRequestAsync(stream, "RECORD rtsp://127.0.0.1/stream RTSP/1.0\r\nCSeq: 3\r\nSession: test\r\n\r\n", cancellation.Token).ConfigureAwait(false);

            var frame = AlacTestFrames.CreateUncompressedStereoFrame((100, -100), (200, -200));
            var payload = EncryptRaopPayload(frame, aesKey, aesIv);
            var serverDataPort = ParseTransportPort(setup, "server_port");
            using var udp = new UdpClient(new IPEndPoint(IPAddress.Loopback, 0));
            await udp.SendAsync(CreateRtpPacket(payload), new IPEndPoint(IPAddress.Loopback, serverDataPort), cancellation.Token).ConfigureAwait(false);

            var received = await WaitForLogEventAsync(
                logger,
                static e => e.Event == "rtp_udp_packet"
                    && Equals(e.Details.GetValueOrDefault("channel"), "data")
                    && Equals(e.Details.GetValueOrDefault("alacFrameHeaderValid"), true)
                    && Equals(e.Details.GetValueOrDefault("pcmDecoded"), true)
                    && Equals(e.Details.GetValueOrDefault("pcmBytes"), 8)
                    && Equals(e.Details.GetValueOrDefault("pcmSampleCount"), 2)
                    && Equals(e.Details.GetValueOrDefault("pcmChannelCount"), 2)
                    && e.Details.GetValueOrDefault("pcmChannelMinimumSamples") is int[] minimums
                    && minimums.SequenceEqual([100, -200])
                    && e.Details.GetValueOrDefault("pcmChannelMaximumSamples") is int[] maximums
                    && maximums.SequenceEqual([200, -100]),
                cancellation.Token).ConfigureAwait(false);

            cancellation.Cancel();
            return received;
        }
        finally
        {
            cancellation.Cancel();
            await IgnoreExpectedShutdownAsync(serverTask).ConfigureAwait(false);
        }
    }

    public static async Task<bool> WritesDecodedPcmToAudioSinkAndKeepsDiagnosticsAsync()
    {
        var port = GetFreeTcpPort();
        var logger = new TestStructuredLogger();
        var sink = new RecordingPcmAudioSink();
        var aesKey = Hex("00112233445566778899aabbccddeeff");
        var aesIv = Hex("0102030405060708090a0b0c0d0e0f10");
        var server = new RtspServer(IPAddress.Loopback, port, logger, aesKeyDecryptor: new FixedAesKeyDecryptor(aesKey), audioSink: sink);
        using var cancellation = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var serverTask = server.RunAsync(cancellation.Token);

        try
        {
            await WaitForPortAsync(port, cancellation.Token).ConfigureAwait(false);

            using var client = new TcpClient();
            await client.ConnectAsync(IPAddress.Loopback, port, cancellation.Token).ConfigureAwait(false);
            await using var stream = client.GetStream();

            await SendRequestAsync(
                stream,
                CreateAnnounceRequest(1, Convert.ToBase64String(aesIv), Convert.ToBase64String([0x01, 0x02, 0x03])),
                cancellation.Token).ConfigureAwait(false);
            var setup = await SendRequestAsync(stream, "SETUP rtsp://127.0.0.1/stream RTSP/1.0\r\nCSeq: 2\r\nTransport: RTP/AVP/UDP;unicast;mode=record;control_port=6001;timing_port=6002\r\n\r\n", cancellation.Token).ConfigureAwait(false);
            await SendRequestAsync(stream, "RECORD rtsp://127.0.0.1/stream RTSP/1.0\r\nCSeq: 3\r\nSession: test\r\n\r\n", cancellation.Token).ConfigureAwait(false);

            var frame = AlacTestFrames.CreateUncompressedStereoFrame((100, -100), (200, -200));
            var payload = EncryptRaopPayload(frame, aesKey, aesIv);
            var serverDataPort = ParseTransportPort(setup, "server_port");
            using var udp = new UdpClient(new IPEndPoint(IPAddress.Loopback, 0));
            await udp.SendAsync(CreateRtpPacket(payload), new IPEndPoint(IPAddress.Loopback, serverDataPort), cancellation.Token).ConfigureAwait(false);

            var received = await WaitForLogEventAsync(
                logger,
                static e => e.Event == "rtp_udp_packet"
                    && Equals(e.Details.GetValueOrDefault("channel"), "data")
                    && Equals(e.Details.GetValueOrDefault("pcmDecoded"), true)
                    && Equals(e.Details.GetValueOrDefault("pcmPlaybackEnabled"), true)
                    && Equals(e.Details.GetValueOrDefault("pcmPlaybackAccepted"), true)
                    && Equals(e.Details.GetValueOrDefault("pcmPlaybackFramesSubmitted"), 2)
                    && Equals(e.Details.GetValueOrDefault("pcmPlaybackBytesSubmitted"), 8),
                cancellation.Token).ConfigureAwait(false);

            cancellation.Cancel();
            return received
                && sink.WriteCount == 1
                && sink.ResetCount >= 1
                && sink.LastPcmBytes is { } lastBytes
                && lastBytes.SequenceEqual(AlacTestFrames.CreateExpectedPcm((100, -100), (200, -200)));
        }
        finally
        {
            cancellation.Cancel();
            await IgnoreExpectedShutdownAsync(serverTask).ConfigureAwait(false);
            sink.Dispose();
        }
    }

    public static async Task<bool> ResetsAudioSinkAcrossRtspLifecycleAsync()
    {
        var port = GetFreeTcpPort();
        var logger = new TestStructuredLogger();
        var sink = new RecordingPcmAudioSink();
        var server = new RtspServer(IPAddress.Loopback, port, logger, audioSink: sink);
        using var cancellation = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var serverTask = server.RunAsync(cancellation.Token);

        try
        {
            await WaitForPortAsync(port, cancellation.Token).ConfigureAwait(false);

            using (var client = new TcpClient())
            {
                await client.ConnectAsync(IPAddress.Loopback, port, cancellation.Token).ConfigureAwait(false);
                await using var stream = client.GetStream();

                var setup = await SendSetupAsync(stream, 1, cancellation.Token).ConfigureAwait(false);
                var record = await SendRequestAsync(stream, "RECORD rtsp://127.0.0.1/stream RTSP/1.0\r\nCSeq: 2\r\nSession: test\r\n\r\n", cancellation.Token).ConfigureAwait(false);
                var pause = await SendRequestAsync(stream, "PAUSE rtsp://127.0.0.1/stream RTSP/1.0\r\nCSeq: 3\r\nSession: test\r\n\r\n", cancellation.Token).ConfigureAwait(false);
                var resume = await SendRequestAsync(stream, "RECORD rtsp://127.0.0.1/stream RTSP/1.0\r\nCSeq: 4\r\nSession: test\r\n\r\n", cancellation.Token).ConfigureAwait(false);
                var flush = await SendRequestAsync(stream, "FLUSH rtsp://127.0.0.1/stream RTSP/1.0\r\nCSeq: 5\r\nSession: test\r\n\r\n", cancellation.Token).ConfigureAwait(false);
                var teardown = await SendRequestAsync(stream, "TEARDOWN rtsp://127.0.0.1/stream RTSP/1.0\r\nCSeq: 6\r\nSession: test\r\n\r\n", cancellation.Token).ConfigureAwait(false);

                if (!IsOk(setup) || !IsOk(record) || !IsOk(pause) || !IsOk(resume) || !IsOk(flush) || !IsOk(teardown))
                {
                    return false;
                }
            }

            using (var client = new TcpClient())
            {
                await client.ConnectAsync(IPAddress.Loopback, port, cancellation.Token).ConfigureAwait(false);
                await using var stream = client.GetStream();
                var setup = await SendSetupAsync(stream, 1, cancellation.Token).ConfigureAwait(false);
                var record = await SendRequestAsync(stream, "RECORD rtsp://127.0.0.1/stream RTSP/1.0\r\nCSeq: 2\r\nSession: test\r\n\r\n", cancellation.Token).ConfigureAwait(false);
                if (!IsOk(setup) || !IsOk(record))
                {
                    return false;
                }
            }

            var disconnected = await WaitForLogEventAsync(
                logger,
                static e => e.Event == "audio_playback_reset" && Equals(e.Details.GetValueOrDefault("reason"), "disconnect"),
                cancellation.Token).ConfigureAwait(false);

            cancellation.Cancel();
            var resetReasons = GetPlaybackResetReasons(logger).ToArray();
            return disconnected
                && resetReasons.Count(static r => r == "record") >= 3
                && resetReasons.Contains("pause", StringComparer.Ordinal)
                && resetReasons.Contains("flush", StringComparer.Ordinal)
                && resetReasons.Contains("teardown", StringComparer.Ordinal)
                && resetReasons.Contains("disconnect", StringComparer.Ordinal)
                && sink.ResetCount >= 6;
        }
        finally
        {
            cancellation.Cancel();
            await IgnoreExpectedShutdownAsync(serverTask).ConfigureAwait(false);
            sink.Dispose();
        }
    }

    public static async Task<bool> ResetsAudioSinkWhenActiveSessionIsReplacedAsync()
    {
        var port = GetFreeTcpPort();
        var logger = new TestStructuredLogger();
        var sink = new RecordingPcmAudioSink();
        var server = new RtspServer(IPAddress.Loopback, port, logger, audioSink: sink);
        using var cancellation = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var serverTask = server.RunAsync(cancellation.Token);

        try
        {
            await WaitForPortAsync(port, cancellation.Token).ConfigureAwait(false);

            using var firstClient = new TcpClient();
            await firstClient.ConnectAsync(IPAddress.Loopback, port, cancellation.Token).ConfigureAwait(false);
            await using var firstStream = firstClient.GetStream();
            var firstSetup = await SendSetupAsync(firstStream, 1, cancellation.Token).ConfigureAwait(false);
            var firstRecord = await SendRequestAsync(firstStream, "RECORD rtsp://127.0.0.1/stream RTSP/1.0\r\nCSeq: 2\r\nSession: first\r\n\r\n", cancellation.Token).ConfigureAwait(false);
            if (!IsOk(firstSetup) || !IsOk(firstRecord))
            {
                return false;
            }

            using (var secondClient = new TcpClient())
            {
                await secondClient.ConnectAsync(IPAddress.Loopback, port, cancellation.Token).ConfigureAwait(false);
                await using var secondStream = secondClient.GetStream();
                var secondSetup = await SendSetupAsync(secondStream, 1, cancellation.Token).ConfigureAwait(false);
                var secondRecord = await SendRequestAsync(secondStream, "RECORD rtsp://127.0.0.1/stream RTSP/1.0\r\nCSeq: 2\r\nSession: second\r\n\r\n", cancellation.Token).ConfigureAwait(false);
                if (!IsOk(secondSetup) || !IsOk(secondRecord))
                {
                    return false;
                }
            }

            var replaced = await WaitForLogEventAsync(
                logger,
                static e => e.Event == "active_session_replaced",
                cancellation.Token).ConfigureAwait(false);
            var reset = await WaitForLogEventAsync(
                logger,
                static e => e.Event == "audio_playback_reset" && Equals(e.Details.GetValueOrDefault("reason"), "session_replaced"),
                cancellation.Token).ConfigureAwait(false);

            cancellation.Cancel();
            return replaced && reset && sink.ResetCount >= 3;
        }
        finally
        {
            cancellation.Cancel();
            await IgnoreExpectedShutdownAsync(serverTask).ConfigureAwait(false);
            sink.Dispose();
        }
    }

    public static async Task<bool> DoesNotReplaceActiveSessionForOptionsOnlyConnectionsAsync()
    {
        var port = GetFreeTcpPort();
        var logger = new TestStructuredLogger();
        var sink = new RecordingPcmAudioSink();
        var server = new RtspServer(IPAddress.Loopback, port, logger, audioSink: sink);
        using var cancellation = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var serverTask = server.RunAsync(cancellation.Token);

        try
        {
            await WaitForPortAsync(port, cancellation.Token).ConfigureAwait(false);

            using var playbackClient = new TcpClient();
            await playbackClient.ConnectAsync(IPAddress.Loopback, port, cancellation.Token).ConfigureAwait(false);
            await using var playbackStream = playbackClient.GetStream();
            var setup = await SendSetupAsync(playbackStream, 1, cancellation.Token).ConfigureAwait(false);
            var record = await SendRequestAsync(playbackStream, "RECORD rtsp://127.0.0.1/stream RTSP/1.0\r\nCSeq: 2\r\nSession: playback\r\n\r\n", cancellation.Token).ConfigureAwait(false);
            if (!IsOk(setup) || !IsOk(record))
            {
                return false;
            }

            using (var probeClient = new TcpClient())
            {
                await probeClient.ConnectAsync(IPAddress.Loopback, port, cancellation.Token).ConfigureAwait(false);
                await using var probeStream = probeClient.GetStream();
                var options = await SendRequestAsync(probeStream, "OPTIONS * RTSP/1.0\r\nCSeq: 1\r\n\r\n", cancellation.Token).ConfigureAwait(false);
                if (!IsOk(options))
                {
                    return false;
                }
            }

            await Task.Delay(100, cancellation.Token).ConfigureAwait(false);
            var pause = await SendRequestAsync(playbackStream, "PAUSE rtsp://127.0.0.1/stream RTSP/1.0\r\nCSeq: 3\r\nSession: playback\r\n\r\n", cancellation.Token).ConfigureAwait(false);
            cancellation.Cancel();

            var resetReasons = GetPlaybackResetReasons(logger).ToArray();
            return IsOk(pause)
                && !logger.Events.Any(static e => e.Event == "active_session_replaced")
                && resetReasons.Contains("pause", StringComparer.Ordinal);
        }
        finally
        {
            cancellation.Cancel();
            await IgnoreExpectedShutdownAsync(serverTask).ConfigureAwait(false);
            sink.Dispose();
        }
    }

    public static async Task<bool> PublishesDacpRemoteControlSessionAfterSetupAsync()
    {
        var port = GetFreeTcpPort();
        var logger = new TestStructuredLogger();
        var dacpSink = new RecordingDacpRemoteControlSink();
        var server = new RtspServer(IPAddress.Loopback, port, logger, dacpRemoteControlSink: dacpSink);
        using var cancellation = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var serverTask = server.RunAsync(cancellation.Token);

        try
        {
            await WaitForPortAsync(port, cancellation.Token).ConfigureAwait(false);

            using var client = new TcpClient();
            await client.ConnectAsync(IPAddress.Loopback, port, cancellation.Token).ConfigureAwait(false);
            await using var stream = client.GetStream();

            var options = await SendRequestAsync(
                stream,
                "OPTIONS * RTSP/1.0\r\nCSeq: 1\r\nDACP-ID: ABCDEF0123456789\r\nActive-Remote: 123456789\r\n\r\n",
                cancellation.Token).ConfigureAwait(false);
            if (!IsOk(options) || dacpSink.CurrentSession is not null)
            {
                return false;
            }

            var setup = await SendRequestAsync(
                stream,
                "SETUP rtsp://127.0.0.1/stream RTSP/1.0\r\nCSeq: 2\r\nDACP-ID: ABCDEF0123456789\r\nActive-Remote: 123456789\r\nTransport: RTP/AVP/UDP;unicast;mode=record;control_port=6001;timing_port=6002\r\n\r\n",
                cancellation.Token).ConfigureAwait(false);

            var published = await WaitForConditionAsync(
                () => dacpSink.CurrentSession?.DacpId == "ABCDEF0123456789"
                    && dacpSink.CurrentSession?.ActiveRemote == "123456789",
                cancellation.Token).ConfigureAwait(false);

            cancellation.Cancel();
            return IsOk(setup)
                && published
                && logger.Events.Any(static e => e.Event == "dacp_remote_control_headers_received"
                    && Equals(e.Details.GetValueOrDefault("dacpIdLength"), 16)
                    && Equals(e.Details.GetValueOrDefault("activeRemoteLength"), 9))
                && !logger.Events.Any(static e => e.Details.Values.Any(v =>
                    v is string text && (text == "ABCDEF0123456789" || text == "123456789")));
        }
        finally
        {
            cancellation.Cancel();
            await IgnoreExpectedShutdownAsync(serverTask).ConfigureAwait(false);
        }
    }

    public static async Task<bool> DoesNotReplaceDacpRemoteControlForOptionsOnlyConnectionsAsync()
    {
        var port = GetFreeTcpPort();
        var logger = new TestStructuredLogger();
        var dacpSink = new RecordingDacpRemoteControlSink();
        var server = new RtspServer(IPAddress.Loopback, port, logger, dacpRemoteControlSink: dacpSink);
        using var cancellation = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var serverTask = server.RunAsync(cancellation.Token);

        try
        {
            await WaitForPortAsync(port, cancellation.Token).ConfigureAwait(false);

            using var playbackClient = new TcpClient();
            await playbackClient.ConnectAsync(IPAddress.Loopback, port, cancellation.Token).ConfigureAwait(false);
            await using var playbackStream = playbackClient.GetStream();
            var setup = await SendRequestAsync(
                playbackStream,
                "SETUP rtsp://127.0.0.1/stream RTSP/1.0\r\nCSeq: 1\r\nDACP-ID: FIRSTDACP00000001\r\nActive-Remote: 111111\r\nTransport: RTP/AVP/UDP;unicast;mode=record;control_port=6001;timing_port=6002\r\n\r\n",
                cancellation.Token).ConfigureAwait(false);
            if (!IsOk(setup))
            {
                return false;
            }

            var firstPublished = await WaitForConditionAsync(
                () => dacpSink.CurrentSession?.DacpId == "FIRSTDACP00000001",
                cancellation.Token).ConfigureAwait(false);
            if (!firstPublished)
            {
                return false;
            }

            using (var probeClient = new TcpClient())
            {
                await probeClient.ConnectAsync(IPAddress.Loopback, port, cancellation.Token).ConfigureAwait(false);
                await using var probeStream = probeClient.GetStream();
                var options = await SendRequestAsync(
                    probeStream,
                    "OPTIONS * RTSP/1.0\r\nCSeq: 1\r\nDACP-ID: SECONDDACP0000002\r\nActive-Remote: 222222\r\n\r\n",
                    cancellation.Token).ConfigureAwait(false);
                if (!IsOk(options))
                {
                    return false;
                }
            }

            await Task.Delay(100, cancellation.Token).ConfigureAwait(false);
            var current = dacpSink.CurrentSession;
            cancellation.Cancel();
            return current?.DacpId == "FIRSTDACP00000001"
                && current.ActiveRemote == "111111"
                && dacpSink.ClearReasons.Count == 0;
        }
        finally
        {
            cancellation.Cancel();
            await IgnoreExpectedShutdownAsync(serverTask).ConfigureAwait(false);
        }
    }

    public static async Task<bool> ReappliesRetainedPlaybackVolumeAcrossReconnectAsync()
    {
        var port = GetFreeTcpPort();
        var logger = new TestStructuredLogger();
        var sink = new RecordingPcmAudioSink();
        var server = new RtspServer(IPAddress.Loopback, port, logger, audioSink: sink);
        using var cancellation = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var serverTask = server.RunAsync(cancellation.Token);
        var expectedGain = Math.Pow(10.0, -12.5 / 20.0);

        try
        {
            await WaitForPortAsync(port, cancellation.Token).ConfigureAwait(false);

            using (var firstClient = new TcpClient())
            {
                await firstClient.ConnectAsync(IPAddress.Loopback, port, cancellation.Token).ConfigureAwait(false);
                await using var firstStream = firstClient.GetStream();
                var setup = await SendSetupAsync(firstStream, 1, cancellation.Token).ConfigureAwait(false);
                var record = await SendRequestAsync(firstStream, "RECORD rtsp://127.0.0.1/stream RTSP/1.0\r\nCSeq: 2\r\nSession: first\r\n\r\n", cancellation.Token).ConfigureAwait(false);
                var volume = await SendRequestAsync(firstStream, CreateSetParameterRequest(3, "text/parameters", Encoding.ASCII.GetBytes("volume: -12.500000\r\n")), cancellation.Token).ConfigureAwait(false);
                var flush = await SendRequestAsync(firstStream, "FLUSH rtsp://127.0.0.1/stream RTSP/1.0\r\nCSeq: 4\r\nSession: first\r\n\r\n", cancellation.Token).ConfigureAwait(false);
                var teardown = await SendRequestAsync(firstStream, "TEARDOWN rtsp://127.0.0.1/stream RTSP/1.0\r\nCSeq: 5\r\nSession: first\r\n\r\n", cancellation.Token).ConfigureAwait(false);
                if (!IsOk(setup) || !IsOk(record) || !IsOk(volume) || !IsOk(flush) || !IsOk(teardown))
                {
                    return false;
                }
            }

            if (Math.Abs(sink.PlaybackLinearGain - 1.0) > 0.000001)
            {
                return false;
            }

            using (var secondClient = new TcpClient())
            {
                await secondClient.ConnectAsync(IPAddress.Loopback, port, cancellation.Token).ConfigureAwait(false);
                await using var secondStream = secondClient.GetStream();
                var setup = await SendSetupAsync(secondStream, 1, cancellation.Token).ConfigureAwait(false);
                var record = await SendRequestAsync(secondStream, "RECORD rtsp://127.0.0.1/stream RTSP/1.0\r\nCSeq: 2\r\nSession: second\r\n\r\n", cancellation.Token).ConfigureAwait(false);
                if (!IsOk(setup) || !IsOk(record))
                {
                    return false;
                }

                if (Math.Abs(sink.PlaybackLinearGain - expectedGain) >= 0.000001)
                {
                    return false;
                }
            }

            cancellation.Cancel();
            return logger.Events.Any(static e => e.Event == "audio_playback_volume_applied"
                    && Equals(e.Details.GetValueOrDefault("reason"), "flush"))
                && logger.Events.Any(static e => e.Event == "audio_playback_volume_applied"
                    && Equals(e.Details.GetValueOrDefault("reason"), "record")
                    && Equals(e.Details.GetValueOrDefault("retained"), true));
        }
        finally
        {
            cancellation.Cancel();
            await IgnoreExpectedShutdownAsync(serverTask).ConfigureAwait(false);
            sink.Dispose();
        }
    }

    public static async Task<bool> HandlesNowPlayingSetParametersAsync()
    {
        var port = GetFreeTcpPort();
        var logger = new TestStructuredLogger();
        var sink = new RecordingNowPlayingSink();
        var audioSink = new RecordingPcmAudioSink();
        var server = new RtspServer(IPAddress.Loopback, port, logger, audioSink: audioSink, nowPlayingSink: sink);
        using var cancellation = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var serverTask = server.RunAsync(cancellation.Token);

        try
        {
            await WaitForPortAsync(port, cancellation.Token).ConfigureAwait(false);

            using var client = new TcpClient();
            await client.ConnectAsync(IPAddress.Loopback, port, cancellation.Token).ConfigureAwait(false);
            await using var stream = client.GetStream();

            var textBody = Encoding.ASCII.GetBytes("volume: -12.500000\r\nprogress: 44100/88200/176400\r\n");
            var textResponse = await SendRequestAsync(
                stream,
                CreateSetParameterRequest(1, "text/parameters", textBody),
                cancellation.Token).ConfigureAwait(false);

            var metadataBody = DmapContainer(
                "mlit",
                DmapText("minm", "Track Title"),
                DmapText("asar", "Track Artist"),
                DmapText("asal", "Track Album"));
            var metadataResponse = await SendRequestAsync(
                stream,
                CreateSetParameterRequest(2, "application/x-dmap-tagged", metadataBody),
                cancellation.Token).ConfigureAwait(false);

            byte[] artworkBody = [0xff, 0xd8, 0xff, 0xd9];
            var artworkResponse = await SendRequestAsync(
                stream,
                CreateSetParameterRequest(3, "image/jpeg", artworkBody),
                cancellation.Token).ConfigureAwait(false);

            var receivedArtworkLog = await WaitForLogEventAsync(
                logger,
                static e => e.Event == "now_playing_artwork"
                    && Equals(e.Details.GetValueOrDefault("mimeType"), "image/jpeg")
                    && Equals(e.Details.GetValueOrDefault("bytes"), 4)
                    && !e.Details.ContainsKey("artworkBytes"),
                cancellation.Token).ConfigureAwait(false);

            var state = sink.State;
            cancellation.Cancel();

            return IsOk(textResponse)
                && IsOk(metadataResponse)
                && IsOk(artworkResponse)
                && receivedArtworkLog
                && state.Title == "Track Title"
                && state.Artist == "Track Artist"
                && state.Album == "Track Album"
                && state.Volume?.Decibels == -12.5
                && state.Volume?.Muted == false
                && Math.Abs(audioSink.PlaybackLinearGain - Math.Pow(10.0, -12.5 / 20.0)) < 0.000001
                && !audioSink.PlaybackMuted
                && state.Progress?.Position == TimeSpan.FromSeconds(1)
                && state.Progress?.Duration == TimeSpan.FromSeconds(3)
                && state.ArtworkMimeType == "image/jpeg"
                && state.ArtworkBytes is { } bytes
                && bytes.SequenceEqual(artworkBody);
        }
        finally
        {
            cancellation.Cancel();
            await IgnoreExpectedShutdownAsync(serverTask).ConfigureAwait(false);
        }
    }

    public static async Task<bool> LogsUnsupportedNowPlayingMetadataAsync()
    {
        var port = GetFreeTcpPort();
        var logger = new TestStructuredLogger();
        var sink = new RecordingNowPlayingSink();
        var server = new RtspServer(IPAddress.Loopback, port, logger, nowPlayingSink: sink);
        using var cancellation = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var serverTask = server.RunAsync(cancellation.Token);

        try
        {
            await WaitForPortAsync(port, cancellation.Token).ConfigureAwait(false);

            using var client = new TcpClient();
            await client.ConnectAsync(IPAddress.Loopback, port, cancellation.Token).ConfigureAwait(false);
            await using var stream = client.GetStream();

            var unsupportedBody = DmapContainer("mlit", DmapTag("zzzz", Encoding.UTF8.GetBytes("ignored")));
            var unsupportedResponse = await SendRequestAsync(
                stream,
                CreateSetParameterRequest(1, "application/x-dmap-tagged", unsupportedBody),
                cancellation.Token).ConfigureAwait(false);

            byte[] malformedBody =
            [
                0x6d, 0x69, 0x6e, 0x6d,
                0x00, 0x00, 0x00, 0x08,
                0x41
            ];
            var malformedResponse = await SendRequestAsync(
                stream,
                CreateSetParameterRequest(2, "application/x-dmap-tagged", malformedBody),
                cancellation.Token).ConfigureAwait(false);

            var emptyLogged = await WaitForLogEventAsync(
                logger,
                static e => e.Event == "now_playing_metadata_empty"
                    && Equals(e.Details.GetValueOrDefault("dmapTagCount"), 2),
                cancellation.Token).ConfigureAwait(false);
            var parseFailureLogged = await WaitForLogEventAsync(
                logger,
                static e => e.Event == "now_playing_metadata_parse_failed"
                    && Equals(e.Details.GetValueOrDefault("bytes"), 9),
                cancellation.Token).ConfigureAwait(false);

            var state = sink.State;
            cancellation.Cancel();

            return IsOk(unsupportedResponse)
                && IsOk(malformedResponse)
                && emptyLogged
                && parseFailureLogged
                && string.IsNullOrWhiteSpace(state.Title)
                && string.IsNullOrWhiteSpace(state.Artist)
                && string.IsNullOrWhiteSpace(state.Album);
        }
        finally
        {
            cancellation.Cancel();
            await IgnoreExpectedShutdownAsync(serverTask).ConfigureAwait(false);
        }
    }

    private static async Task RunSilentTeardownTargetAsync(TcpListener listener, CancellationToken cancellationToken)
    {
        using var client = await listener.AcceptTcpClientAsync(cancellationToken).ConfigureAwait(false);
        await using var stream = client.GetStream();
        while (!cancellationToken.IsCancellationRequested)
        {
            var request = await RtspMessageReader.ReadAsync(stream, cancellationToken).ConfigureAwait(false);
            if (request is null)
            {
                return;
            }

            if (string.Equals(request.Method, "TEARDOWN", StringComparison.OrdinalIgnoreCase))
            {
                await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken).ConfigureAwait(false);
                return;
            }

            var responseHeaders = request.Method switch
            {
                "SETUP" => "Transport: RTP/AVP/UDP;unicast;mode=record;server_port=9000;control_port=9001;timing_port=9002\r\nSession: silent-target\r\n",
                "RECORD" => "Audio-Latency: 1\r\n",
                _ => string.Empty
            };
            var response = $"RTSP/1.0 200 OK\r\n{responseHeaders}Content-Length: 0\r\n\r\n";
            await stream.WriteAsync(Encoding.ASCII.GetBytes(response), cancellationToken).ConfigureAwait(false);
        }
    }

    private static int GetFreeTcpPort()
    {
        return GetFreeTcpPort(IPAddress.Loopback);
    }

    private static int GetFreeTcpPort(IPAddress address)
    {
        var listener = new TcpListener(address, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        listener.Stop();
        return port;
    }

    private static async Task<bool> CanConnectIpv6LoopbackAsync()
    {
        var listener = new TcpListener(IPAddress.IPv6Loopback, 0);
        try
        {
            listener.Start();
            var port = ((IPEndPoint)listener.LocalEndpoint).Port;
            using var client = new TcpClient(AddressFamily.InterNetworkV6);
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(1));
            await client.ConnectAsync(IPAddress.IPv6Loopback, port, timeout.Token).ConfigureAwait(false);
            return true;
        }
        catch (SocketException ex) when (ex.SocketErrorCode is SocketError.AccessDenied
            or SocketError.AddressNotAvailable
            or SocketError.NetworkUnreachable
            or SocketError.HostUnreachable)
        {
            return false;
        }
        finally
        {
            listener.Stop();
        }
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

        throw new TimeoutException("RTSP test server did not start listening.");
    }

    private static async Task WaitForPortAsync(int port, CancellationToken cancellationToken)
    {
        await WaitForPortAsync(IPAddress.Loopback, port, cancellationToken).ConfigureAwait(false);
    }

    private static async Task WaitForPortAsync(IPAddress address, int port, CancellationToken cancellationToken)
    {
        for (var i = 0; i < 50; i++)
        {
            try
            {
                using var client = new TcpClient(address.AddressFamily);
                await client.ConnectAsync(address, port, cancellationToken).ConfigureAwait(false);
                return;
            }
            catch (SocketException)
            {
                await Task.Delay(50, cancellationToken).ConfigureAwait(false);
            }
        }

        throw new TimeoutException("RTSP test server did not start listening.");
    }

    private static async Task<bool> WaitForLogEventAsync(TestStructuredLogger logger, Func<WinAirReceiver.Diagnostics.StructuredLogEvent, bool> predicate, CancellationToken cancellationToken)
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

    private static async Task<bool> WaitForConditionAsync(Func<bool> predicate, CancellationToken cancellationToken)
    {
        while (!cancellationToken.IsCancellationRequested)
        {
            if (predicate())
            {
                return true;
            }

            await Task.Delay(25, cancellationToken).ConfigureAwait(false);
        }

        return false;
    }

    private static bool IsOk(string response)
    {
        return response.Contains("RTSP/1.0 200 OK", StringComparison.Ordinal);
    }

    private static IEnumerable<string> GetPlaybackResetReasons(TestStructuredLogger logger)
    {
        return logger.Events
            .Where(static e => e.Event == "audio_playback_reset")
            .Select(static e => e.Details.GetValueOrDefault("reason"))
            .OfType<string>();
    }

    private static async Task<string> SendRequestAsync(NetworkStream stream, string request, CancellationToken cancellationToken)
    {
        var requestBytes = Encoding.ASCII.GetBytes(request);
        return await SendRequestAsync(stream, requestBytes, cancellationToken).ConfigureAwait(false);
    }

    private static Task<string> SendSetupAsync(NetworkStream stream, int cseq, CancellationToken cancellationToken)
    {
        var request = string.Create(
            System.Globalization.CultureInfo.InvariantCulture,
            $"SETUP rtsp://127.0.0.1/stream RTSP/1.0\r\nCSeq: {cseq}\r\nTransport: RTP/AVP/UDP;unicast;mode=record;control_port=6001;timing_port=6002\r\n\r\n");
        return SendRequestAsync(stream, request, cancellationToken);
    }

    private static async Task<string> SendRequestAsync(NetworkStream stream, byte[] requestBytes, CancellationToken cancellationToken)
    {
        await stream.WriteAsync(requestBytes, cancellationToken).ConfigureAwait(false);
        await stream.FlushAsync(cancellationToken).ConfigureAwait(false);

        var buffer = new byte[4096];
        var read = await stream.ReadAsync(buffer, cancellationToken).ConfigureAwait(false);
        return Encoding.ASCII.GetString(buffer, 0, read);
    }

    private static int ParseTransportPort(string response, string key)
    {
        var transportLine = response
            .Split("\r\n", StringSplitOptions.RemoveEmptyEntries)
            .First(static line => line.StartsWith("Transport:", StringComparison.OrdinalIgnoreCase));

        var prefix = key + "=";
        var portValue = transportLine
            .Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .First(part => part.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))[prefix.Length..];

        return int.Parse(portValue, System.Globalization.CultureInfo.InvariantCulture);
    }

    private static string CreateAnnounceRequest(
        int cseq,
        string aesIvBase64 = "AAAAAAAAAAAAAAAAAAAAAA==",
        string rsaAesKeyBase64 = "AQID",
        string? authorizationHeader = null)
    {
        var body = "v=0\r\n"
            + "o=iTunes 0 0 IN IP4 127.0.0.1\r\n"
            + "s=iTunes\r\n"
            + "c=IN IP4 127.0.0.1\r\n"
            + "t=0 0\r\n"
            + "m=audio 0 RTP/AVP 96\r\n"
            + "a=rtpmap:96 AppleLossless\r\n"
            + "a=fmtp:96 352 0 16 40 10 14 2 255 0 0 44100\r\n"
            + $"a=aesiv:{aesIvBase64}\r\n"
            + $"a=rsaaeskey:{rsaAesKeyBase64}\r\n";

        var authorizationLine = string.IsNullOrWhiteSpace(authorizationHeader)
            ? string.Empty
            : $"Authorization: {authorizationHeader}\r\n";
        return string.Create(
            System.Globalization.CultureInfo.InvariantCulture,
            $"ANNOUNCE rtsp://127.0.0.1/stream RTSP/1.0\r\nCSeq: {cseq}\r\n{authorizationLine}Content-Type: application/sdp\r\nContent-Length: {Encoding.ASCII.GetByteCount(body)}\r\n\r\n{body}");
    }

    private static string CreateDigestAuthorization(
        string username,
        string password,
        string method,
        string uri,
        string realm,
        string nonce)
    {
        var ha1 = Md5Hex($"{username}:{realm}:{password}");
        var ha2 = Md5Hex($"{method}:{uri}");
        var response = Md5Hex($"{ha1}:{nonce}:{ha2}");
        return $"Digest username=\"{username}\", realm=\"{realm}\", nonce=\"{nonce}\", uri=\"{uri}\", response=\"{response}\", algorithm=MD5";
    }

    private static bool TryGetAuthenticateParameter(string response, string parameterName, out string value)
    {
        value = string.Empty;
        var header = response
            .Split("\r\n", StringSplitOptions.RemoveEmptyEntries)
            .FirstOrDefault(static line => line.StartsWith("WWW-Authenticate:", StringComparison.OrdinalIgnoreCase));
        if (header is null)
        {
            return false;
        }

        value = ExtractDigestParameter(header[(header.IndexOf(':') + 1)..].Trim(), parameterName);
        return value.Length > 0;
    }

    private static string ExtractDigestParameter(string headerValue, string parameterName)
    {
        var value = headerValue.Trim();
        if (value.StartsWith("Digest ", StringComparison.OrdinalIgnoreCase))
        {
            value = value["Digest ".Length..];
        }

        foreach (var part in value.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var separator = part.IndexOf('=');
            if (separator <= 0)
            {
                continue;
            }

            var name = part[..separator].Trim();
            if (!string.Equals(name, parameterName, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var parameterValue = part[(separator + 1)..].Trim();
            if (parameterValue.Length >= 2 && parameterValue[0] == '"' && parameterValue[^1] == '"')
            {
                parameterValue = parameterValue[1..^1];
            }

            return parameterValue;
        }

        return string.Empty;
    }

    private static byte[] CreateSetParameterRequest(int cseq, string contentType, byte[] body)
    {
        var header = Encoding.ASCII.GetBytes(
            string.Create(
                System.Globalization.CultureInfo.InvariantCulture,
                $"SET_PARAMETER rtsp://127.0.0.1/stream RTSP/1.0\r\nCSeq: {cseq}\r\nContent-Type: {contentType}\r\nContent-Length: {body.Length}\r\n\r\n"));
        var request = new byte[header.Length + body.Length];
        header.CopyTo(request, 0);
        body.CopyTo(request, header.Length);
        return request;
    }

    private static byte[] DmapText(string tag, string value)
    {
        return DmapTag(tag, Encoding.UTF8.GetBytes(value));
    }

    private static byte[] DmapContainer(string tag, params byte[][] children)
    {
        return DmapTag(tag, children.SelectMany(static child => child).ToArray());
    }

    private static byte[] DmapTag(string tag, byte[] payload)
    {
        var bytes = new byte[8 + payload.Length];
        Encoding.ASCII.GetBytes(tag).CopyTo(bytes, 0);
        BinaryPrimitives.WriteUInt32BigEndian(bytes.AsSpan(4, 4), checked((uint)payload.Length));
        payload.CopyTo(bytes, 8);
        return bytes;
    }

    private static byte[] CreateRtpPacket()
    {
        return CreateRtpPacket([0x00, 0x01, 0x02, 0x03]);
    }

    private static byte[] CreateRtpPacket(
        ReadOnlySpan<byte> payload,
        ushort sequenceNumber = 0x1234,
        uint timestamp = 0x01020304)
    {
        var packet = new byte[12 + payload.Length];
        packet[0] = 0x80;
        packet[1] = 0x60;
        BinaryPrimitives.WriteUInt16BigEndian(packet.AsSpan(2, 2), sequenceNumber);
        BinaryPrimitives.WriteUInt32BigEndian(packet.AsSpan(4, 4), timestamp);
        BinaryPrimitives.WriteUInt32BigEndian(packet.AsSpan(8, 4), 0x05060708);
        payload.CopyTo(packet.AsSpan(12));
        return packet;
    }

    private static byte[] EncryptRaopPayload(byte[] frame, byte[] key, byte[] iv)
    {
        var encryptedBlockBytes = frame.Length - (frame.Length % 16);
        var payload = frame.ToArray();
        if (encryptedBlockBytes == 0)
        {
            return payload;
        }

        using var aes = Aes.Create();
        aes.Mode = CipherMode.CBC;
        aes.Padding = PaddingMode.None;
        using var transform = aes.CreateEncryptor(key, iv);
        var encrypted = transform.TransformFinalBlock(frame, 0, encryptedBlockBytes);
        encrypted.CopyTo(payload, 0);
        return payload;
    }

    private static byte[] Hex(string value)
    {
        var bytes = new byte[value.Length / 2];
        for (var i = 0; i < bytes.Length; i++)
        {
            bytes[i] = Convert.ToByte(value.Substring(i * 2, 2), 16);
        }

        return bytes;
    }

    private static string Md5Hex(string value)
    {
        return Convert.ToHexString(MD5.HashData(Encoding.UTF8.GetBytes(value))).ToLowerInvariant();
    }

    private static bool LogContainsText(TestStructuredLogger logger, string text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return false;
        }

        return logger.Events.Any(e => e.Details.Values.Any(value => LogValueContainsText(value, text)));
    }

    private static bool LogValueContainsText(object? value, string text)
    {
        return value switch
        {
            string stringValue => stringValue.Contains(text, StringComparison.Ordinal),
            IEnumerable<string> stringValues => stringValues.Any(v => v.Contains(text, StringComparison.Ordinal)),
            IReadOnlyDictionary<string, object?> dictionary => dictionary.Values.Any(v => LogValueContainsText(v, text)),
            System.Collections.IDictionary dictionary => dictionary.Values.Cast<object?>().Any(v => LogValueContainsText(v, text)),
            System.Collections.IEnumerable enumerable when value is not string => enumerable.Cast<object?>().Any(v => LogValueContainsText(v, text)),
            _ => false
        };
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

    private sealed class FixedChallengeResponder(string response) : IAppleChallengeResponder
    {
        public string? CreateResponse(string challengeBase64, IPAddress localAddress) => response;
    }

    private sealed class RecordingChallengeResponder(string response) : IAppleChallengeResponder
    {
        public IPAddress? LastLocalAddress { get; private set; }

        public string? CreateResponse(string challengeBase64, IPAddress localAddress)
        {
            LastLocalAddress = localAddress;
            return response;
        }
    }

    private sealed class FixedAesKeyDecryptor(byte[] aesKey) : IRaopAesKeyDecryptor
    {
        public byte[] DecryptAesKey(ReadOnlySpan<byte> encryptedAesKey) => aesKey.ToArray();
    }

    private sealed class DroppingPcmAudioSink : IPcmAudioSink
    {
        public const int PaddingFrames = 17;

        public string Name => "dropping-test-sink";

        public PcmAudioSinkWriteResult Write(AlacPcmBuffer pcm, RaopAudioFormat format)
        {
            return new PcmAudioSinkWriteResult(
                Accepted: false,
                FramesSubmitted: 0,
                BytesSubmitted: 0,
                FramesDropped: pcm.SampleCount,
                BytesDropped: pcm.InterleavedLittleEndianBytes.Length,
                AvailableFrames: 0,
                PaddingFrames: PaddingFrames,
                Error: "test_backpressure");
        }

        public void SetPlaybackVolume(double linearGain, bool muted)
        {
        }

        public void Reset()
        {
        }

        public void Dispose()
        {
        }
    }

    private sealed class AggregatingPcmAudioSink(int paddingFrames) : IPcmAudioSink
    {
        private readonly object gate = new();
        private readonly List<byte> pcmBytes = [];

        public string Name => "aggregating-test-sink";

        public int TotalBytes
        {
            get
            {
                lock (gate)
                {
                    return pcmBytes.Count;
                }
            }
        }

        public byte[] GetPcmBytes()
        {
            lock (gate)
            {
                return pcmBytes.ToArray();
            }
        }

        public PcmAudioSinkWriteResult Write(AlacPcmBuffer pcm, RaopAudioFormat format)
        {
            lock (gate)
            {
                pcmBytes.AddRange(pcm.InterleavedLittleEndianBytes);
            }

            return new PcmAudioSinkWriteResult(
                Accepted: true,
                FramesSubmitted: pcm.SampleCount,
                BytesSubmitted: pcm.InterleavedLittleEndianBytes.Length,
                FramesDropped: 0,
                BytesDropped: 0,
                AvailableFrames: 4096,
                PaddingFrames: paddingFrames,
                Error: null);
        }

        public void SetPlaybackVolume(double linearGain, bool muted)
        {
        }

        public void Reset()
        {
            lock (gate)
            {
                pcmBytes.Clear();
            }
        }

        public void Dispose()
        {
        }
    }

    private sealed class RecordingPcmAudioSink : IPcmAudioSink
    {
        private readonly object gate = new();
        private byte[]? lastPcmBytes;
        private double playbackLinearGain = 1.0;
        private bool playbackMuted;
        private int resetCount;
        private int writeCount;

        public string Name => "test-recording-sink";

        public int ResetCount
        {
            get
            {
                lock (gate)
                {
                    return resetCount;
                }
            }
        }

        public int WriteCount
        {
            get
            {
                lock (gate)
                {
                    return writeCount;
                }
            }
        }

        public double PlaybackLinearGain
        {
            get
            {
                lock (gate)
                {
                    return playbackLinearGain;
                }
            }
        }

        public bool PlaybackMuted
        {
            get
            {
                lock (gate)
                {
                    return playbackMuted;
                }
            }
        }

        public byte[]? LastPcmBytes
        {
            get
            {
                lock (gate)
                {
                    return lastPcmBytes?.ToArray();
                }
            }
        }

        public PcmAudioSinkWriteResult Write(AlacPcmBuffer pcm, RaopAudioFormat format)
        {
            lock (gate)
            {
                writeCount++;
                lastPcmBytes = pcm.InterleavedLittleEndianBytes.ToArray();
            }

            return new PcmAudioSinkWriteResult(
                Accepted: true,
                FramesSubmitted: pcm.SampleCount,
                BytesSubmitted: pcm.InterleavedLittleEndianBytes.Length,
                FramesDropped: 0,
                BytesDropped: 0,
                AvailableFrames: 256,
                PaddingFrames: 0,
                Error: null);
        }

        public void SetPlaybackVolume(double linearGain, bool muted)
        {
            lock (gate)
            {
                playbackLinearGain = linearGain;
                playbackMuted = muted;
            }
        }

        public void Reset()
        {
            lock (gate)
            {
                resetCount++;
            }
        }

        public void Dispose()
        {
        }
    }

    private sealed class RecordingDacpRemoteControlSink : IDacpRemoteControlSink
    {
        private readonly object gate = new();
        private DacpRemoteControlSession? currentSession;
        private readonly List<string> clearReasons = [];

        public DacpRemoteControlSession? CurrentSession
        {
            get
            {
                lock (gate)
                {
                    return currentSession;
                }
            }
        }

        public IReadOnlyList<string> ClearReasons
        {
            get
            {
                lock (gate)
                {
                    return clearReasons.ToArray();
                }
            }
        }

        public void UpdateSession(DacpRemoteControlSession session)
        {
            lock (gate)
            {
                currentSession = session;
            }
        }

        public void ClearSession(DacpRemoteControlSession? session, string reason)
        {
            lock (gate)
            {
                if (session is null || currentSession is null || currentSession.SameControlIdentity(session))
                {
                    currentSession = null;
                    clearReasons.Add(reason);
                }
            }
        }
    }

    private sealed class RecordingNowPlayingSink : INowPlayingSink
    {
        private readonly object gate = new();
        private NowPlayingState state = NowPlayingState.Empty;

        public NowPlayingState State
        {
            get
            {
                lock (gate)
                {
                    return state.Snapshot();
                }
            }
        }

        public void UpdateMetadata(NowPlayingMetadata metadata)
        {
            lock (gate)
            {
                state = state.WithMetadata(metadata, DateTimeOffset.Now);
            }
        }

        public void UpdateArtwork(string mimeType, byte[] bytes)
        {
            lock (gate)
            {
                state = state.WithArtwork(mimeType, bytes, DateTimeOffset.Now);
            }
        }

        public void UpdateProgress(NowPlayingProgress progress)
        {
            lock (gate)
            {
                state = state.WithProgress(progress, DateTimeOffset.Now);
            }
        }

        public void UpdateVolume(NowPlayingVolume volume)
        {
            lock (gate)
            {
                state = state.WithVolume(volume, DateTimeOffset.Now);
            }
        }

        public void Reset()
        {
            lock (gate)
            {
                state = NowPlayingState.Empty;
            }
        }
    }
}
