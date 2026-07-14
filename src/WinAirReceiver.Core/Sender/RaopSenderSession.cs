// SPDX-License-Identifier: GPL-3.0-or-later

using WinAirReceiver.Raop;

namespace WinAirReceiver.Sender;

public sealed class RaopSenderSession
{
    public const int FallbackAudioLatencyFrames = 11_025;
    private readonly object gate = new();
    private readonly RaopSenderEncryptionSession? encryption;
    private readonly RaopPacketHistory packetHistory;
    private ushort nextSequenceNumber;
    private uint nextRtpTimestamp;

    public RaopSenderSession(
        RaopAudioFormat format,
        int dataPort,
        int controlPort,
        int timingPort,
        int audioLatencyFrames,
        ushort initialSequenceNumber,
        uint initialRtpTimestamp,
        uint ssrc,
        RaopSenderEncryptionSession? encryption = null,
        RaopPacketHistory? packetHistory = null)
    {
        ArgumentNullException.ThrowIfNull(format);
        ValidatePort(dataPort, nameof(dataPort));
        ValidatePort(controlPort, nameof(controlPort));
        ValidatePort(timingPort, nameof(timingPort));
        if (audioLatencyFrames <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(audioLatencyFrames), "Audio latency must be positive.");
        }

        Format = format;
        DataPort = dataPort;
        ControlPort = controlPort;
        TimingPort = timingPort;
        AudioLatencyFrames = audioLatencyFrames;
        nextSequenceNumber = initialSequenceNumber;
        nextRtpTimestamp = initialRtpTimestamp;
        Ssrc = ssrc;
        this.encryption = encryption;
        this.packetHistory = packetHistory ?? new RaopPacketHistory();
    }

    public RaopAudioFormat Format { get; }

    public int DataPort { get; }

    public int ControlPort { get; }

    public int TimingPort { get; }

    public int AudioLatencyFrames { get; }

    public ushort NextSequenceNumber
    {
        get
        {
            lock (gate)
            {
                return nextSequenceNumber;
            }
        }
    }

    public uint NextRtpTimestamp
    {
        get
        {
            lock (gate)
            {
                return nextRtpTimestamp;
            }
        }
    }

    public uint Ssrc { get; }

    public bool EncryptionEnabled => encryption is not null;

    public RaopPacketHistory PacketHistory => packetHistory;

    public RaopAudioPacket CreatePacket(ReadOnlySpan<byte> interleavedPcm, int frameCount)
    {
        lock (gate)
        {
            var sequenceNumber = nextSequenceNumber;
            var rtpTimestamp = nextRtpTimestamp;
            var payload = RaopAlacFrameEncoder.EncodeUncompressed(Format, interleavedPcm, frameCount);
            if (encryption is not null)
            {
                payload = encryption.EncryptAudioPayload(payload);
            }

            var packet = RtpAudioPacketizer.CreatePacket(checked((byte)Format.PayloadType), sequenceNumber, rtpTimestamp, Ssrc, payload);
            nextSequenceNumber++;
            nextRtpTimestamp = unchecked(nextRtpTimestamp + (uint)frameCount);
            var audioPacket = new RaopAudioPacket(packet, sequenceNumber, rtpTimestamp, frameCount);
            packetHistory.Add(audioPacket);
            return audioPacket;
        }
    }

    private static void ValidatePort(int port, string parameterName)
    {
        if (port is < 1 or > 65_535)
        {
            throw new ArgumentOutOfRangeException(parameterName, "UDP port must be between 1 and 65535.");
        }
    }
}

public sealed record RaopAudioPacket(byte[] Bytes, ushort SequenceNumber, uint RtpTimestamp, int FrameCount);
