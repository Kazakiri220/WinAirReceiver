// SPDX-License-Identifier: GPL-3.0-or-later

using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using WinAirReceiver.Alac;
using WinAirReceiver.Audio;
using WinAirReceiver.Raop;
using WinAirReceiver.Rtsp;

namespace WinAirReceiver.Core.Tests;

public static class RtspIntegrationSmokeTests
{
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

                var record = await SendRequestAsync(stream, "RECORD rtsp://127.0.0.1/stream RTSP/1.0\r\nCSeq: 1\r\nSession: test\r\n\r\n", cancellation.Token).ConfigureAwait(false);
                var pause = await SendRequestAsync(stream, "PAUSE rtsp://127.0.0.1/stream RTSP/1.0\r\nCSeq: 2\r\nSession: test\r\n\r\n", cancellation.Token).ConfigureAwait(false);
                var resume = await SendRequestAsync(stream, "RECORD rtsp://127.0.0.1/stream RTSP/1.0\r\nCSeq: 3\r\nSession: test\r\n\r\n", cancellation.Token).ConfigureAwait(false);
                var flush = await SendRequestAsync(stream, "FLUSH rtsp://127.0.0.1/stream RTSP/1.0\r\nCSeq: 4\r\nSession: test\r\n\r\n", cancellation.Token).ConfigureAwait(false);
                var teardown = await SendRequestAsync(stream, "TEARDOWN rtsp://127.0.0.1/stream RTSP/1.0\r\nCSeq: 5\r\nSession: test\r\n\r\n", cancellation.Token).ConfigureAwait(false);

                if (!IsOk(record) || !IsOk(pause) || !IsOk(resume) || !IsOk(flush) || !IsOk(teardown))
                {
                    return false;
                }
            }

            using (var client = new TcpClient())
            {
                await client.ConnectAsync(IPAddress.Loopback, port, cancellation.Token).ConfigureAwait(false);
                await using var stream = client.GetStream();
                var record = await SendRequestAsync(stream, "RECORD rtsp://127.0.0.1/stream RTSP/1.0\r\nCSeq: 1\r\nSession: test\r\n\r\n", cancellation.Token).ConfigureAwait(false);
                if (!IsOk(record))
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
            var firstRecord = await SendRequestAsync(firstStream, "RECORD rtsp://127.0.0.1/stream RTSP/1.0\r\nCSeq: 1\r\nSession: first\r\n\r\n", cancellation.Token).ConfigureAwait(false);
            if (!IsOk(firstRecord))
            {
                return false;
            }

            using (var secondClient = new TcpClient())
            {
                await secondClient.ConnectAsync(IPAddress.Loopback, port, cancellation.Token).ConfigureAwait(false);
                await using var secondStream = secondClient.GetStream();
                var secondRecord = await SendRequestAsync(secondStream, "RECORD rtsp://127.0.0.1/stream RTSP/1.0\r\nCSeq: 1\r\nSession: second\r\n\r\n", cancellation.Token).ConfigureAwait(false);
                if (!IsOk(secondRecord))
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

    private static string CreateAnnounceRequest(int cseq, string aesIvBase64 = "AAAAAAAAAAAAAAAAAAAAAA==", string rsaAesKeyBase64 = "AQID")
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

        return string.Create(
            System.Globalization.CultureInfo.InvariantCulture,
            $"ANNOUNCE rtsp://127.0.0.1/stream RTSP/1.0\r\nCSeq: {cseq}\r\nContent-Type: application/sdp\r\nContent-Length: {Encoding.ASCII.GetByteCount(body)}\r\n\r\n{body}");
    }

    private static byte[] CreateRtpPacket()
    {
        return CreateRtpPacket([0x00, 0x01, 0x02, 0x03]);
    }

    private static byte[] CreateRtpPacket(ReadOnlySpan<byte> payload)
    {
        var packet = new byte[12 + payload.Length];
        ReadOnlySpan<byte> header =
        [
            0x80, 0x60, 0x12, 0x34,
            0x01, 0x02, 0x03, 0x04,
            0x05, 0x06, 0x07, 0x08
        ];
        header.CopyTo(packet);
        payload.CopyTo(packet.AsSpan(header.Length));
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
        public string? CreateResponse(string challengeBase64) => response;
    }

    private sealed class FixedAesKeyDecryptor(byte[] aesKey) : IRaopAesKeyDecryptor
    {
        public byte[] DecryptAesKey(ReadOnlySpan<byte> encryptedAesKey) => aesKey.ToArray();
    }

    private sealed class RecordingPcmAudioSink : IPcmAudioSink
    {
        private readonly object gate = new();
        private byte[]? lastPcmBytes;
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
}
