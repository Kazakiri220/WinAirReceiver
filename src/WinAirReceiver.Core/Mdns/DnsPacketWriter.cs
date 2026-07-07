// SPDX-License-Identifier: GPL-3.0-or-later

using System.Buffers.Binary;
using System.Net;
using System.Net.Sockets;
using System.Text;

namespace WinAirReceiver.Mdns;

internal sealed class DnsPacketWriter
{
    private readonly MemoryStream stream = new();
    private ushort answerCount;

    public DnsPacketWriter()
    {
        WriteUInt16(0);      // ID
        WriteUInt16(0x8400); // response + authoritative answer
        WriteUInt16(0);      // questions
        WriteUInt16(0);      // answers, patched by ToArray
        WriteUInt16(0);      // authority
        WriteUInt16(0);      // additional
    }

    public void AddPtr(string name, string target, uint ttl)
    {
        WriteRecordHeader(name, type: 12, @class: 1, ttl);
        WriteRData(buffer => buffer.WriteName(target));
    }

    public void AddSrv(string name, ushort port, string target, uint ttl)
    {
        WriteRecordHeader(name, type: 33, @class: 0x8001, ttl);
        WriteRData(buffer =>
        {
            buffer.WriteUInt16(0); // priority
            buffer.WriteUInt16(0); // weight
            buffer.WriteUInt16(port);
            buffer.WriteName(target);
        });
    }

    public void AddTxt(string name, IReadOnlyList<string> records, uint ttl)
    {
        WriteRecordHeader(name, type: 16, @class: 0x8001, ttl);
        WriteRData(buffer =>
        {
            foreach (var record in records)
            {
                var bytes = Encoding.UTF8.GetBytes(record);
                if (bytes.Length > 255)
                {
                    throw new InvalidOperationException($"DNS-SD TXT record is too long: {record}");
                }

                buffer.stream.WriteByte((byte)bytes.Length);
                buffer.stream.Write(bytes);
            }
        });
    }

    public void AddA(string name, IPAddress address, uint ttl)
    {
        if (address.AddressFamily != AddressFamily.InterNetwork)
        {
            throw new ArgumentException("DNS A records require an IPv4 address.", nameof(address));
        }

        WriteRecordHeader(name, type: 1, @class: 0x8001, ttl);
        var bytes = address.GetAddressBytes();
        WriteUInt16((ushort)bytes.Length);
        stream.Write(bytes);
        answerCount++;
    }

    public void AddAaaa(string name, IPAddress address, uint ttl)
    {
        if (address.AddressFamily != AddressFamily.InterNetworkV6)
        {
            throw new ArgumentException("DNS AAAA records require an IPv6 address.", nameof(address));
        }

        WriteRecordHeader(name, type: 28, @class: 0x8001, ttl);
        var bytes = address.GetAddressBytes();
        WriteUInt16((ushort)bytes.Length);
        stream.Write(bytes);
        answerCount++;
    }

    public void AddAddress(string name, IPAddress address, uint ttl)
    {
        if (address.AddressFamily == AddressFamily.InterNetwork)
        {
            AddA(name, address, ttl);
            return;
        }

        if (address.AddressFamily == AddressFamily.InterNetworkV6)
        {
            AddAaaa(name, address, ttl);
            return;
        }

        throw new ArgumentException($"Unsupported DNS address family: {address.AddressFamily}.", nameof(address));
    }

    public byte[] ToArray()
    {
        var bytes = stream.ToArray();
        BinaryPrimitives.WriteUInt16BigEndian(bytes.AsSpan(6, 2), answerCount);
        return bytes;
    }

    private void WriteRecordHeader(string name, ushort type, ushort @class, uint ttl)
    {
        WriteName(name);
        WriteUInt16(type);
        WriteUInt16(@class);
        WriteUInt32(ttl);
    }

    private void WriteRData(Action<DnsPacketWriter> write)
    {
        var data = new DnsPacketWriter(skipHeader: true);
        write(data);
        var bytes = data.stream.ToArray();
        WriteUInt16((ushort)bytes.Length);
        stream.Write(bytes);
        answerCount++;
    }

    private DnsPacketWriter(bool skipHeader)
    {
        if (!skipHeader)
        {
            throw new InvalidOperationException("Use public constructor for DNS packets.");
        }
    }

    private void WriteName(string name)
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

    private void WriteUInt16(int value)
    {
        Span<byte> bytes = stackalloc byte[2];
        BinaryPrimitives.WriteUInt16BigEndian(bytes, (ushort)value);
        stream.Write(bytes);
    }

    private void WriteUInt32(uint value)
    {
        Span<byte> bytes = stackalloc byte[4];
        BinaryPrimitives.WriteUInt32BigEndian(bytes, value);
        stream.Write(bytes);
    }
}
