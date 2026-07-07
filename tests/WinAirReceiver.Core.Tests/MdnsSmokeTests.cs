// SPDX-License-Identifier: GPL-3.0-or-later

using System.Buffers.Binary;
using System.Net;
using System.Net.Sockets;
using System.Text;
using WinAirReceiver.Mdns;

namespace WinAirReceiver.Core.Tests;

public static class MdnsSmokeTests
{
    public static bool ResponseContainsRaopRecords()
    {
        var profile = MdnsServiceProfile.Create(
            "AABBCCDDEEFF",
            "Windows AirPlay",
            IPAddress.Parse("192.168.50.194"),
            5000);
        var publisher = new MdnsPublisher(profile, new TestStructuredLogger());
        var response = publisher.BuildResponseForTest();
        var answers = DnsPacketReader.ReadAnswers(response);

        return answers.Count == 4
            && answers.Any(static a => a.Type == 12)
            && answers.Any(static a => a.Type == 33)
            && answers.Any(static a => a.Type == 16)
            && answers.Any(static a => a.Type == 1)
            && answers.Any(a => string.Equals(a.Name, ReceiverDefaults.RaopServiceType + ".", StringComparison.OrdinalIgnoreCase))
            && answers.Any(a => string.Equals(a.Name, "aabbccddeeff@windows airplay._raop._tcp.local.", StringComparison.OrdinalIgnoreCase));
    }

    public static bool ResponseContainsIpv6AaaaRecord()
    {
        var profile = MdnsServiceProfile.Create(
            "AABBCCDDEEFF",
            "Windows AirPlay",
            IPAddress.Parse("fe80::1234"),
            5000);
        var publisher = new MdnsPublisher(profile, new TestStructuredLogger());
        var response = publisher.BuildResponseForTest();
        var answers = DnsPacketReader.ReadAnswers(response);
        var addressRecord = answers.FirstOrDefault(static a => a.Type == 28);

        return answers.Count == 4
            && !answers.Any(static a => a.Type == 1)
            && addressRecord is not null
            && string.Equals(addressRecord.Name, "winaireceiver-aabbccddeeff.local.", StringComparison.OrdinalIgnoreCase)
            && addressRecord.Data.Length == 16
            && new IPAddress(addressRecord.Data).Equals(IPAddress.Parse("fe80::1234"));
    }

    public static bool RespondsToAaaaQueries()
    {
        var profile = MdnsServiceProfile.Create(
            "AABBCCDDEEFF",
            "Windows AirPlay",
            IPAddress.Parse("fe80::1234"),
            5000);
        var publisher = new MdnsPublisher(profile, new TestStructuredLogger());

        return publisher.ShouldRespondForTest(new DnsQuestion(profile.HostFullName, 28, 1))
            && publisher.ShouldRespondForTest(new DnsQuestion(profile.ServiceType, 255, 1))
            && !publisher.ShouldRespondForTest(new DnsQuestion("unrelated.local.", 28, 1));
    }

    public static bool Ipv6ServiceProfilePreservesInterfaceIndex()
    {
        var address = IPAddress.Parse("fe80::1234");
        address.ScopeId = 17;
        var profile = MdnsServiceProfile.Create(
            "AABBCCDDEEFF",
            "Windows AirPlay",
            address,
            5000);

        return profile.InterfaceIndex == 17;
    }

    public static bool Ipv6MulticastEndpointUsesInterfaceScope()
    {
        var profile = MdnsServiceProfile.Create(
            "AABBCCDDEEFF",
            "Windows AirPlay",
            IPAddress.Parse("fe80::1234"),
            5000,
            interfaceIndex: 18);
        var publisher = new MdnsPublisher(profile, new TestStructuredLogger());
        var endpoint = publisher.MulticastEndpointForTest();

        return endpoint.Port == ReceiverDefaults.MdnsPort
            && endpoint.Address.AddressFamily == AddressFamily.InterNetworkV6
            && endpoint.Address.ScopeId == 18
            && endpoint.Address.GetAddressBytes().SequenceEqual(IPAddress.Parse(ReceiverDefaults.MdnsIpv6MulticastAddress).GetAddressBytes());
    }

    public static bool ResponseAdvertisesPasswordRequirement()
    {
        var profile = MdnsServiceProfile.Create(
            "AABBCCDDEEFF",
            "Windows AirPlay",
            IPAddress.Parse("192.168.50.194"),
            5000,
            requiresPassword: true);
        var publisher = new MdnsPublisher(profile, new TestStructuredLogger());
        var response = publisher.BuildResponseForTest();
        var txt = DnsPacketReader.ReadAnswers(response)
            .Where(static a => a.Type == 16)
            .SelectMany(static a => ReadTxtRecords(a.Data))
            .ToArray();

        return txt.Contains("pw=true", StringComparer.Ordinal)
            && !txt.Contains("pw=false", StringComparer.Ordinal);
    }

    public static bool ReaderParsesCompressedResourceRecords()
    {
        var packet = CreateCompressedPtrResponse();
        var answers = DnsPacketReader.ReadResourceRecords(packet);
        var ptr = answers.SingleOrDefault(static answer => answer.Type == 12);

        if (ptr is null)
        {
            return false;
        }

        var target = DnsPacketReader.ReadNameAt(packet, ptr.DataOffset);
        return answers.Count == 1
            && string.Equals(ptr.Name, "_dacp._tcp.local.", StringComparison.Ordinal)
            && string.Equals(target, "aabbccddeeff._dacp._tcp.local.", StringComparison.Ordinal);
    }

    public static bool ReaderRejectsInvalidCompressionPointer()
    {
        try
        {
            _ = DnsPacketReader.ReadQuestions(CreateInvalidCompressionPointerQuery());
            return false;
        }
        catch (FormatException ex)
        {
            return ex.Message.Contains("pointer", StringComparison.OrdinalIgnoreCase);
        }
    }

    private static IEnumerable<string> ReadTxtRecords(byte[] data)
    {
        var offset = 0;
        while (offset < data.Length)
        {
            var length = data[offset++];
            if (offset + length > data.Length)
            {
                yield break;
            }

            yield return Encoding.UTF8.GetString(data, offset, length);
            offset += length;
        }
    }

    private static byte[] CreateCompressedPtrResponse()
    {
        using var stream = new MemoryStream();
        WriteUInt16(stream, 0); // ID
        WriteUInt16(stream, 0x8400); // response + authoritative answer
        WriteUInt16(stream, 1); // questions
        WriteUInt16(stream, 1); // answers
        WriteUInt16(stream, 0); // authority
        WriteUInt16(stream, 0); // additional

        var serviceNameOffset = checked((ushort)stream.Position);
        WriteName(stream, "_dacp._tcp.local.");
        WriteUInt16(stream, 12);
        WriteUInt16(stream, 1);

        WritePointer(stream, serviceNameOffset);
        WriteUInt16(stream, 12);
        WriteUInt16(stream, 1);
        WriteUInt32(stream, 120);

        using var data = new MemoryStream();
        WriteLabel(data, "AABBCCDDEEFF");
        WritePointer(data, serviceNameOffset);
        var bytes = data.ToArray();
        WriteUInt16(stream, bytes.Length);
        stream.Write(bytes);
        return stream.ToArray();
    }

    private static byte[] CreateInvalidCompressionPointerQuery()
    {
        using var stream = new MemoryStream();
        WriteUInt16(stream, 0); // ID
        WriteUInt16(stream, 0); // query
        WriteUInt16(stream, 1); // questions
        WriteUInt16(stream, 0); // answers
        WriteUInt16(stream, 0); // authority
        WriteUInt16(stream, 0); // additional
        WritePointer(stream, 255);
        WriteUInt16(stream, 1);
        WriteUInt16(stream, 1);
        return stream.ToArray();
    }

    private static void WriteName(Stream stream, string name)
    {
        foreach (var label in name.TrimEnd('.').Split('.', StringSplitOptions.RemoveEmptyEntries))
        {
            WriteLabel(stream, label);
        }

        stream.WriteByte(0);
    }

    private static void WriteLabel(Stream stream, string label)
    {
        var bytes = Encoding.UTF8.GetBytes(label);
        stream.WriteByte((byte)bytes.Length);
        stream.Write(bytes);
    }

    private static void WritePointer(Stream stream, int offset)
    {
        WriteUInt16(stream, 0xC000 | offset);
    }

    private static void WriteUInt16(Stream stream, int value)
    {
        Span<byte> bytes = stackalloc byte[2];
        BinaryPrimitives.WriteUInt16BigEndian(bytes, (ushort)value);
        stream.Write(bytes);
    }

    private static void WriteUInt32(Stream stream, uint value)
    {
        Span<byte> bytes = stackalloc byte[4];
        BinaryPrimitives.WriteUInt32BigEndian(bytes, value);
        stream.Write(bytes);
    }
}
