// SPDX-License-Identifier: GPL-3.0-or-later

namespace WinAirReceiver.Rtp;

public readonly record struct RtpPacketHeader(
    byte Version,
    bool Padding,
    bool Extension,
    byte CsrcCount,
    bool Marker,
    byte PayloadType,
    ushort SequenceNumber,
    uint Timestamp,
    uint Ssrc)
{
    public const int BaseHeaderSize = 12;

    public static bool TryParse(ReadOnlySpan<byte> packet, out RtpPacketHeader header)
    {
        header = default;
        if (packet.Length < BaseHeaderSize)
        {
            return false;
        }

        var first = packet[0];
        var second = packet[1];
        var version = (byte)(first >> 6);
        var csrcCount = (byte)(first & 0x0f);

        header = new RtpPacketHeader(
            version,
            (first & 0x20) != 0,
            (first & 0x10) != 0,
            csrcCount,
            (second & 0x80) != 0,
            (byte)(second & 0x7f),
            ReadUInt16BigEndian(packet[2..4]),
            ReadUInt32BigEndian(packet[4..8]),
            ReadUInt32BigEndian(packet[8..12]));

        return version == 2 && packet.Length >= BaseHeaderSize + (csrcCount * 4);
    }

    public static bool TryGetPayloadRange(ReadOnlySpan<byte> packet, out RtpPacketHeader header, out int payloadOffset, out int payloadLength)
    {
        payloadOffset = 0;
        payloadLength = 0;

        if (!TryParse(packet, out header))
        {
            return false;
        }

        var offset = BaseHeaderSize + (header.CsrcCount * 4);
        if (header.Extension)
        {
            if (packet.Length < offset + 4)
            {
                return false;
            }

            var extensionLengthWords = ReadUInt16BigEndian(packet[(offset + 2)..(offset + 4)]);
            offset += 4 + (extensionLengthWords * 4);
        }

        var end = packet.Length;
        if (header.Padding)
        {
            var paddingBytes = packet[^1];
            if (paddingBytes == 0 || paddingBytes > packet.Length - offset)
            {
                return false;
            }

            end -= paddingBytes;
        }

        if (offset > end)
        {
            return false;
        }

        payloadOffset = offset;
        payloadLength = end - offset;
        return true;
    }

    private static ushort ReadUInt16BigEndian(ReadOnlySpan<byte> bytes)
    {
        return (ushort)((bytes[0] << 8) | bytes[1]);
    }

    private static uint ReadUInt32BigEndian(ReadOnlySpan<byte> bytes)
    {
        return ((uint)bytes[0] << 24)
            | ((uint)bytes[1] << 16)
            | ((uint)bytes[2] << 8)
            | bytes[3];
    }
}
