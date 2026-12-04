// SPDX-License-Identifier: GPL-3.0-or-later

using System.Buffers.Binary;
using System.Net;
using System.Net.Sockets;
using WinAirReceiver.Alac;
using WinAirReceiver.Raop;
using WinAirReceiver.Sender;
using WinAirReceiver.Sdp;

namespace WinAirReceiver.Core.Tests;

internal static class SenderSmokeTests
{
    public static bool EncodesByteEqualUncompressedAlacAndAdvancesRtpState()
    {
        var format = AlacTestFrames.CreateFormat(352);
        var pcm = AlacTestFrames.CreateExpectedPcm((100, -100), (200, -200), (300, -300));
        var session = new RaopSenderSession(
            format,
            dataPort: 6000,
            controlPort: 6001,
            timingPort: 6002,
            audioLatencyFrames: 6174,
            initialSequenceNumber: ushort.MaxValue,
            initialRtpTimestamp: uint.MaxValue - 1,
            ssrc: 0x05060708);

        var first = session.CreatePacket(pcm, frameCount: 3);
        var secondPcm = AlacTestFrames.CreateExpectedPcm((400, -400));
        var second = session.CreatePacket(secondPcm, frameCount: 1);
        var firstPayload = first.Bytes.AsSpan(RtpAudioPacketizer.HeaderBytes);
        var firstDecoded = AlacFrameDecoder.TryDecode(firstPayload, format, out var decoded, out _)
            && decoded is not null
            && decoded.Pcm.InterleavedLittleEndianBytes.SequenceEqual(pcm);

        return firstDecoded
            && first.Bytes[0] == 0x80
            && first.Bytes[1] == 96
            && BinaryPrimitives.ReadUInt16BigEndian(first.Bytes.AsSpan(2, 2)) == ushort.MaxValue
            && BinaryPrimitives.ReadUInt32BigEndian(first.Bytes.AsSpan(4, 4)) == uint.MaxValue - 1
            && BinaryPrimitives.ReadUInt32BigEndian(first.Bytes.AsSpan(8, 4)) == 0x05060708
            && second.SequenceNumber == 0
            && second.RtpTimestamp == 1
            && session.NextSequenceNumber == 1
            && session.NextRtpTimestamp == 2;
    }

    public static bool FormatsUnencryptedSdpAndParsesBoundedTransport()
    {
        var format = AlacTestFrames.CreateFormat(352);
        var sdp = RaopSenderSdp.CreateUnencryptedAnnouncement(format);
        var parsedSdp = SdpParser.Parse(sdp);
        var fmtp = RaopFmtp.Parse(parsedSdp.GetAttribute("fmtp") ?? string.Empty);
        var transportParsed = RaopTransport.TryParseServerPorts(
            "RTP/AVP/UDP;unicast;mode=record;SERVER_PORT=5001;control_port=5002;timing_port=5003",
            out var transport,
            out _);
        var invalidRejected = !RaopTransport.TryParseServerPorts(
            "RTP/AVP/UDP;server_port=70000;control_port=5002;timing_port=5003",
            out _,
            out var invalidError);
        var latency = RaopTransport.ParseAudioLatency("6174", out var usedFallback);
        var fallback = RaopTransport.ParseAudioLatency("hostile", out var missingUsedFallback);

        return !sdp.Contains("aesiv", StringComparison.OrdinalIgnoreCase)
            && !sdp.Contains("rsaaeskey", StringComparison.OrdinalIgnoreCase)
            && fmtp.SamplesPerFrame == 352
            && fmtp.SampleSize == 16
            && fmtp.SampleRate == 44_100
            && transportParsed
            && transport == new RaopTransport(5001, 5002, 5003)
            && invalidRejected
            && invalidError is not null
            && latency == 6174
            && !usedFallback
            && fallback == RaopSenderSession.FallbackAudioLatencyFrames
            && missingUsedFallback;
    }

    public static bool AnchorsNtpToMonotonicClockAndEncodesTimingPackets()
    {
        var fakeClock = new FakeSenderClock(
            timestampFrequency: 1000,
            timestamp: 100,
            utcNow: DateTimeOffset.UnixEpoch);
        var ntpClock = new RaopNtpClock(fakeClock);
        fakeClock.Timestamp = 1600;
        var timestamp = ntpClock.GetTimestamp();
        var expectedTimestamp = (2_208_988_801UL << 32) | 0x80000000UL;

        var sync = RaopTimingPacketEncoder.CreateSyncPacket(
            marker: true,
            currentRtpTimestamp: 0x10203040,
            audioLatencyFrames: 0x100,
            currentNtpTimestamp: 0x0102030405060708);
        byte[] expectedSync =
        [
            0x80, 0xd4, 0x00, 0x07,
            0x10, 0x20, 0x2f, 0x40,
            0x01, 0x02, 0x03, 0x04, 0x05, 0x06, 0x07, 0x08,
            0x10, 0x20, 0x30, 0x40
        ];

        var request = new byte[32];
        request[0] = 0x80;
        request[1] = 0xd2;
        for (var index = 0; index < 8; index++)
        {
            request[24 + index] = checked((byte)(0x11 + index));
        }

        var responseCreated = RaopTimingPacketEncoder.TryCreateTimingResponse(
            request,
            receiveNtpTimestamp: 0x2122232425262728,
            transmitNtpTimestamp: 0x3132333435363738,
            out var response);

        return timestamp == expectedTimestamp
            && sync.SequenceEqual(expectedSync)
            && responseCreated
            && response is { Length: 32 }
            && response.AsSpan(0, 8).SequenceEqual(new byte[] { 0x80, 0x53, 0x00, 0x07, 0x00, 0x00, 0x00, 0x00 })
            && response.AsSpan(8, 8).SequenceEqual(request.AsSpan(24, 8))
            && BinaryPrimitives.ReadUInt64BigEndian(response.AsSpan(16, 8)) == 0x2122232425262728
            && BinaryPrimitives.ReadUInt64BigEndian(response.AsSpan(24, 8)) == 0x3132333435363738
            && !RaopTimingPacketEncoder.TryCreateTimingResponse(request.AsSpan(0, 31), 0, 0, out _);
    }

    public static bool EncryptsAudioAndWrapsSessionKeyForReceiver()
    {
        var encryption = RaopSenderEncryptionSession.CreateBundledCompatibilitySession();
        var encryptedAesKey = Convert.FromBase64String(encryption.EncryptedAesKeyBase64);
        var aesIv = Convert.FromBase64String(encryption.AesIvBase64);
        var keyLoad = RaopPrivateKeyLoader.LoadConfiguredOrBundledKeyBlob(configuredPath: null);
        using var keyDecryptor = new BcryptRaopAesKeyDecryptor(keyLoad.KeyBlob);
        var aesKey = keyDecryptor.DecryptAesKey(encryptedAesKey);
        var plain = Enumerable.Range(0, 35).Select(static value => checked((byte)value)).ToArray();
        var encrypted = encryption.EncryptAudioPayload(plain);
        var decrypted = new RaopAesCbcAudioDecryptor(aesKey, aesIv).Decrypt(encrypted);
        var sdp = RaopSenderSdp.CreateAnnouncement(AlacTestFrames.CreateFormat(352), encryption);

        return encryptedAesKey.Length == 256
            && aesIv.Length == 16
            && !encrypted.SequenceEqual(plain)
            && encrypted.AsSpan(32).SequenceEqual(plain.AsSpan(32))
            && decrypted.Frame.SequenceEqual(plain)
            && sdp.Contains("a=rsaaeskey:", StringComparison.Ordinal)
            && sdp.Contains("a=aesiv:", StringComparison.Ordinal);
    }

    public static bool PacketHistoryWrapsAndFindsSequenceNumbers()
    {
        var history = new RaopPacketHistory(capacity: 2);
        history.Add(new RaopAudioPacket([0x01], 10, 100, 352));
        history.Add(new RaopAudioPacket([0x02], 11, 452, 352));
        history.Add(new RaopAudioPacket([0x03], 12, 804, 352));

        return !history.TryGet(10, out _)
            && history.TryGet(11, out var second)
            && second?.Bytes.SequenceEqual(new byte[] { 0x02 }) == true
            && history.TryGet(12, out var third)
            && third?.Bytes.SequenceEqual(new byte[] { 0x03 }) == true;
    }

    public static bool ParsesRetransmitRequestsAndWrapsOriginalPackets()
    {
        byte[] requestBytes = [0x80, 0xd5, 0x00, 0x07, 0xff, 0xff, 0x00, 0x02];
        var parsed = RaopRetransmitPacketCodec.TryParseRequest(requestBytes, maximumPacketCount: 512, out var request);
        var original = new RaopAudioPacket(
            [0x80, 0x60, 0x12, 0x34, 0x01, 0x02, 0x03, 0x04],
            SequenceNumber: 0x1234,
            RtpTimestamp: 0x01020304,
            FrameCount: 352);
        var reply = RaopRetransmitPacketCodec.CreateReply(original);

        return parsed
            && request.FirstSequenceNumber == ushort.MaxValue
            && request.PacketCount == 2
            && reply.AsSpan(0, 4).SequenceEqual(new byte[] { 0x80, 0xd6, 0x12, 0x34 })
            && reply.AsSpan(4).SequenceEqual(original.Bytes)
            && !RaopRetransmitPacketCodec.TryParseRequest(requestBytes.AsSpan(0, 7), 512, out _)
            && !RaopRetransmitPacketCodec.TryParseRequest([0x81, 0xd5, 0, 7, 0, 1, 0, 1], 512, out _)
            && !RaopRetransmitPacketCodec.TryParseRequest([0x80, 0xd4, 0, 7, 0, 1, 0, 1], 512, out _)
            && !RaopRetransmitPacketCodec.TryParseRequest([0x80, 0xd5, 0, 7, 0, 1, 0, 0], 512, out _)
            && !RaopRetransmitPacketCodec.TryParseRequest([0x80, 0xd5, 0, 7, 0, 1, 2, 1], 512, out _);
    }

    public static async Task<bool> ServicesRetransmitRequestsOverControlChannelAsync()
    {
        using var senderControl = new UdpClient(new IPEndPoint(IPAddress.Loopback, 0));
        using var senderTiming = new UdpClient(new IPEndPoint(IPAddress.Loopback, 0));
        using var receiverControl = new UdpClient(new IPEndPoint(IPAddress.Loopback, 0));
        var receiverControlEndpoint = (IPEndPoint)receiverControl.Client.LocalEndPoint!;
        var senderControlEndpoint = (IPEndPoint)senderControl.Client.LocalEndPoint!;
        var format = AlacTestFrames.CreateFormat(352);
        var session = new RaopSenderSession(
            format,
            dataPort: receiverControlEndpoint.Port,
            controlPort: receiverControlEndpoint.Port,
            timingPort: receiverControlEndpoint.Port,
            audioLatencyFrames: 6174,
            initialSequenceNumber: 0x1234,
            initialRtpTimestamp: 0x01020304,
            ssrc: 0x05060708);
        var original = session.CreatePacket(AlacTestFrames.CreateExpectedPcm((100, -100)), frameCount: 1);
        var logger = new TestStructuredLogger();
        var clock = new RaopNtpClock(new FakeSenderClock(1000, 100, DateTimeOffset.UnixEpoch));
        await using var channel = new RaopTimingChannel(
            senderControl,
            senderTiming,
            IPAddress.Loopback,
            session,
            clock,
            logger);
        channel.Start();

        using var cancellation = new CancellationTokenSource(TimeSpan.FromSeconds(3));
        byte[] request = [0x80, 0xd5, 0x00, 0x01, 0x12, 0x34, 0x00, 0x01];
        await receiverControl.SendAsync(request, senderControlEndpoint, cancellation.Token).ConfigureAwait(false);

        byte[]? reply = null;
        while (!cancellation.IsCancellationRequested)
        {
            var received = await receiverControl.ReceiveAsync(cancellation.Token).ConfigureAwait(false);
            if (received.Buffer.Length >= 2 && (received.Buffer[1] & 0x7f) == 0x56)
            {
                reply = received.Buffer;
                break;
            }
        }

        while (!logger.Events.Any(static entry => entry.Event == "raop_sender_retransmit_request_received"))
        {
            await Task.Delay(TimeSpan.FromMilliseconds(10), cancellation.Token).ConfigureAwait(false);
        }

        return reply is not null
            && reply.AsSpan(0, 4).SequenceEqual(new byte[] { 0x80, 0xd6, 0x12, 0x34 })
            && reply.AsSpan(4).SequenceEqual(original.Bytes)
            && logger.Events.Any(static entry => entry.Event == "raop_sender_retransmit_request_received"
                && Convert.ToInt32(entry.Details.GetValueOrDefault("requestedPackets")) == 1
                && Convert.ToInt32(entry.Details.GetValueOrDefault("servicedPackets")) == 1);
    }

    private sealed class FakeSenderClock(long timestampFrequency, long timestamp, DateTimeOffset utcNow) : IRaopSenderClock
    {
        public long TimestampFrequency { get; } = timestampFrequency;

        public long Timestamp { get; set; } = timestamp;

        public long GetTimestamp() => Timestamp;

        public DateTimeOffset GetUtcNow() => utcNow;
    }
}
