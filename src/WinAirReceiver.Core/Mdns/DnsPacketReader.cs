// SPDX-License-Identifier: GPL-3.0-or-later

using System.Buffers.Binary;
using System.Text;

namespace WinAirReceiver.Mdns;

internal static class DnsPacketReader
{
    public static IReadOnlyList<DnsQuestion> ReadQuestions(ReadOnlySpan<byte> packet)
    {
        if (packet.Length < 12)
        {
            return [];
        }

        var questionCount = BinaryPrimitives.ReadUInt16BigEndian(packet[4..6]);
        var offset = 12;
        var questions = new List<DnsQuestion>(questionCount);

        for (var i = 0; i < questionCount; i++)
        {
            var name = ReadName(packet, ref offset, depth: 0);
            if (offset + 4 > packet.Length)
            {
                break;
            }

            var type = BinaryPrimitives.ReadUInt16BigEndian(packet[offset..(offset + 2)]);
            var @class = BinaryPrimitives.ReadUInt16BigEndian(packet[(offset + 2)..(offset + 4)]);
            offset += 4;
            questions.Add(new DnsQuestion(NormalizeName(name), type, @class));
        }

        return questions;
    }

    public static IReadOnlyList<DnsResourceRecord> ReadAnswers(ReadOnlySpan<byte> packet)
    {
        return ReadResourceRecords(packet, includeAuthorityAndAdditional: false);
    }

    public static IReadOnlyList<DnsResourceRecord> ReadResourceRecords(ReadOnlySpan<byte> packet)
    {
        return ReadResourceRecords(packet, includeAuthorityAndAdditional: true);
    }

    public static string ReadNameAt(ReadOnlySpan<byte> packet, int offset)
    {
        var currentOffset = offset;
        return NormalizeName(ReadName(packet, ref currentOffset, depth: 0));
    }

    private static IReadOnlyList<DnsResourceRecord> ReadResourceRecords(ReadOnlySpan<byte> packet, bool includeAuthorityAndAdditional)
    {
        if (packet.Length < 12)
        {
            return [];
        }

        var questionCount = BinaryPrimitives.ReadUInt16BigEndian(packet[4..6]);
        var answerCount = BinaryPrimitives.ReadUInt16BigEndian(packet[6..8]);
        var authorityCount = BinaryPrimitives.ReadUInt16BigEndian(packet[8..10]);
        var additionalCount = BinaryPrimitives.ReadUInt16BigEndian(packet[10..12]);
        var offset = 12;

        for (var i = 0; i < questionCount; i++)
        {
            _ = ReadName(packet, ref offset, depth: 0);
            offset += 4;
            if (offset > packet.Length)
            {
                return [];
            }
        }

        var recordCount = answerCount + (includeAuthorityAndAdditional ? authorityCount + additionalCount : 0);
        var records = new List<DnsResourceRecord>(recordCount);
        for (var i = 0; i < recordCount; i++)
        {
            var name = ReadName(packet, ref offset, depth: 0);
            if (offset + 10 > packet.Length)
            {
                break;
            }

            var type = BinaryPrimitives.ReadUInt16BigEndian(packet[offset..(offset + 2)]);
            var @class = BinaryPrimitives.ReadUInt16BigEndian(packet[(offset + 2)..(offset + 4)]);
            var ttl = BinaryPrimitives.ReadUInt32BigEndian(packet[(offset + 4)..(offset + 8)]);
            var dataLength = BinaryPrimitives.ReadUInt16BigEndian(packet[(offset + 8)..(offset + 10)]);
            offset += 10;

            if (offset + dataLength > packet.Length)
            {
                break;
            }

            records.Add(new DnsResourceRecord(NormalizeName(name), type, @class, ttl, packet.Slice(offset, dataLength).ToArray(), offset));
            offset += dataLength;
        }

        return records;
    }

    private static string ReadName(ReadOnlySpan<byte> packet, ref int offset, int depth)
    {
        if (depth > 8)
        {
            throw new FormatException("DNS name compression pointer depth exceeded.");
        }

        var labels = new List<string>();
        while (true)
        {
            if (offset >= packet.Length)
            {
                throw new FormatException("DNS name is truncated.");
            }

            var length = packet[offset++];
            if (length == 0)
            {
                break;
            }

            if ((length & 0xC0) == 0xC0)
            {
                if (offset >= packet.Length)
                {
                    throw new FormatException("Invalid DNS compression pointer.");
                }

                var pointer = ((length & 0x3F) << 8) | packet[offset++];
                if (pointer >= packet.Length)
                {
                    throw new FormatException("DNS compression pointer points outside the packet.");
                }

                var pointerOffset = pointer;
                labels.Add(ReadName(packet, ref pointerOffset, depth + 1).TrimEnd('.'));
                break;
            }

            if ((length & 0xC0) != 0 || offset + length > packet.Length)
            {
                throw new FormatException("Invalid DNS label.");
            }

            labels.Add(Encoding.UTF8.GetString(packet.Slice(offset, length)));
            offset += length;
        }

        return string.Join('.', labels) + ".";
    }

    private static string NormalizeName(string name)
    {
        return name.TrimEnd('.').ToLowerInvariant() + ".";
    }
}
