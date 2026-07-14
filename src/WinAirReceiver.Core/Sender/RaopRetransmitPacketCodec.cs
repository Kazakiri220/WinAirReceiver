// SPDX-License-Identifier: GPL-3.0-or-later

using System.Buffers.Binary;

namespace WinAirReceiver.Sender;

internal static class RaopRetransmitPacketCodec
{
    public const int RequestBytes = 8;
    public const int ReplyHeaderBytes = 4;

    public static bool TryParseRequest(
        ReadOnlySpan<byte> packet,
        int maximumPacketCount,
        out RaopRetransmitRequest request)
    {
        request = default;
        if (maximumPacketCount <= 0
            || packet.Length != RequestBytes
            || packet[0] != 0x80
            || (packet[1] & 0x7f) != 0x55)
        {
            return false;
        }

        var packetCount = BinaryPrimitives.ReadUInt16BigEndian(packet[6..8]);
        if (packetCount == 0 || packetCount > maximumPacketCount)
        {
            return false;
        }

        request = new RaopRetransmitRequest(
            BinaryPrimitives.ReadUInt16BigEndian(packet[4..6]),
            packetCount);
        return true;
    }

    public static byte[] CreateReply(RaopAudioPacket audioPacket)
    {
        ArgumentNullException.ThrowIfNull(audioPacket);
        var reply = new byte[checked(ReplyHeaderBytes + audioPacket.Bytes.Length)];
        reply[0] = 0x80;
        reply[1] = 0xd6;
        BinaryPrimitives.WriteUInt16BigEndian(reply.AsSpan(2, 2), audioPacket.SequenceNumber);
        audioPacket.Bytes.CopyTo(reply, ReplyHeaderBytes);
        return reply;
    }
}

internal readonly record struct RaopRetransmitRequest(ushort FirstSequenceNumber, ushort PacketCount);
