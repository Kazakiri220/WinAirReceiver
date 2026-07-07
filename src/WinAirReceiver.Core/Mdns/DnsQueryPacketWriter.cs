// SPDX-License-Identifier: GPL-3.0-or-later

using System.Buffers.Binary;
using System.Text;

namespace WinAirReceiver.Mdns;

internal static class DnsQueryPacketWriter
{
    public static byte[] CreateQuestion(string name, ushort type, ushort @class = 1)
    {
        using var stream = new MemoryStream();
        WriteUInt16(stream, 0); // ID
        WriteUInt16(stream, 0); // query
        WriteUInt16(stream, 1); // questions
        WriteUInt16(stream, 0); // answers
        WriteUInt16(stream, 0); // authority
        WriteUInt16(stream, 0); // additional
        WriteName(stream, name);
        WriteUInt16(stream, type);
        WriteUInt16(stream, @class);
        return stream.ToArray();
    }

    private static void WriteName(Stream stream, string name)
    {
        var normalized = name.TrimEnd('.');
        foreach (var label in normalized.Split('.', StringSplitOptions.RemoveEmptyEntries))
        {
            var bytes = Encoding.UTF8.GetBytes(label);
            if (bytes.Length > 63)
            {
                throw new InvalidOperationException($"DNS label is too long: {label}");
            }

            stream.WriteByte((byte)bytes.Length);
            stream.Write(bytes);
        }

        stream.WriteByte(0);
    }

    private static void WriteUInt16(Stream stream, int value)
    {
        Span<byte> bytes = stackalloc byte[2];
        BinaryPrimitives.WriteUInt16BigEndian(bytes, (ushort)value);
        stream.Write(bytes);
    }
}
