// SPDX-License-Identifier: GPL-3.0-or-later

using System.Buffers.Binary;

namespace WinAirReceiver.Sender;

public static class RtpAudioPacketizer
{
    public const int HeaderBytes = 12;

    public static byte[] CreatePacket(byte payloadType, ushort sequenceNumber, uint timestamp, uint ssrc, ReadOnlySpan<byte> payload)
    {
        if (payloadType > 127)
        {
            throw new ArgumentOutOfRangeException(nameof(payloadType), "RTP payload type must fit seven bits.");
        }

        var packet = new byte[checked(HeaderBytes + payload.Length)];
        packet[0] = 0x80;
        packet[1] = payloadType;
        BinaryPrimitives.WriteUInt16BigEndian(packet.AsSpan(2, 2), sequenceNumber);
        BinaryPrimitives.WriteUInt32BigEndian(packet.AsSpan(4, 4), timestamp);
        BinaryPrimitives.WriteUInt32BigEndian(packet.AsSpan(8, 4), ssrc);
        payload.CopyTo(packet.AsSpan(HeaderBytes));
        return packet;
    }
}
