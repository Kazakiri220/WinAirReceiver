// SPDX-License-Identifier: GPL-3.0-or-later

using System.Buffers.Binary;

namespace WinAirReceiver.Sender;

public static class RaopTimingPacketEncoder
{
    public const byte SyncPayloadType = 84;
    public const byte TimingRequestPayloadType = 82;
    public const byte TimingResponsePayloadType = 83;

    public static byte[] CreateSyncPacket(bool marker, uint currentRtpTimestamp, int audioLatencyFrames, ulong currentNtpTimestamp)
    {
        if (audioLatencyFrames <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(audioLatencyFrames), "Audio latency must be positive.");
        }

        var packet = new byte[20];
        packet[0] = 0x80;
        packet[1] = marker ? (byte)(0x80 | SyncPayloadType) : SyncPayloadType;
        packet[2] = 0;
        packet[3] = 7;
        BinaryPrimitives.WriteUInt32BigEndian(packet.AsSpan(4, 4), unchecked(currentRtpTimestamp - (uint)audioLatencyFrames));
        BinaryPrimitives.WriteUInt64BigEndian(packet.AsSpan(8, 8), currentNtpTimestamp);
        BinaryPrimitives.WriteUInt32BigEndian(packet.AsSpan(16, 4), currentRtpTimestamp);
        return packet;
    }

    public static bool TryCreateTimingResponse(ReadOnlySpan<byte> request, ulong receiveNtpTimestamp, ulong transmitNtpTimestamp, out byte[]? response)
    {
        response = null;
        if (request.Length != 32
            || request[0] != 0x80
            || (request[1] & 0x7f) != TimingRequestPayloadType)
        {
            return false;
        }

        response = new byte[32];
        response[0] = 0x80;
        response[1] = TimingResponsePayloadType;
        response[2] = 0;
        response[3] = 7;
        request.Slice(24, 8).CopyTo(response.AsSpan(8, 8));
        BinaryPrimitives.WriteUInt64BigEndian(response.AsSpan(16, 8), receiveNtpTimestamp);
        BinaryPrimitives.WriteUInt64BigEndian(response.AsSpan(24, 8), transmitNtpTimestamp);
        return true;
    }
}
