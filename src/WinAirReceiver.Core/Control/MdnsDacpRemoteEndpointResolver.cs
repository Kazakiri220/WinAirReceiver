// SPDX-License-Identifier: GPL-3.0-or-later

using System.Buffers.Binary;
using System.Net;
using System.Net.Sockets;
using System.Text;
using WinAirReceiver.Mdns;

namespace WinAirReceiver.Control;

public sealed class MdnsDacpRemoteEndpointResolver : IDacpRemoteEndpointResolver
{
    private const string DacpServiceType = "_dacp._tcp.local.";
    private static readonly IPAddress MulticastAddress = IPAddress.Parse(ReceiverDefaults.MdnsMulticastAddress);
    private static readonly IPEndPoint MulticastEndpoint = new(MulticastAddress, ReceiverDefaults.MdnsPort);
    private static readonly TimeSpan QueryTimeout = TimeSpan.FromMilliseconds(1500);

    public async Task<DacpRemoteEndpoint?> ResolveAsync(
        DacpRemoteControlSession session,
        IPAddress localAddress,
        CancellationToken cancellationToken)
    {
        if (localAddress.AddressFamily != AddressFamily.InterNetwork)
        {
            return null;
        }

        using var client = CreateClient(localAddress);
        var query = DnsQueryPacketWriter.CreateQuestion(DacpServiceType, type: 12, @class: 0x8001);
        await client.SendAsync(query.AsMemory(), MulticastEndpoint, cancellationToken).ConfigureAwait(false);

        var records = new DacpDnsRecords();
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(QueryTimeout);

        while (!timeout.IsCancellationRequested)
        {
            UdpReceiveResult response;
            try
            {
                response = await client.ReceiveAsync(timeout.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
                break;
            }

            AddResponseRecords(response.Buffer, records);
            if (TryFindEndpoint(session, records, out var endpoint))
            {
                return endpoint;
            }
        }

        return null;
    }

    private static UdpClient CreateClient(IPAddress localAddress)
    {
        var socket = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp)
        {
            ExclusiveAddressUse = false
        };
        socket.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, true);
        socket.SetSocketOption(SocketOptionLevel.IP, SocketOptionName.MulticastTimeToLive, 255);
        socket.SetSocketOption(SocketOptionLevel.IP, SocketOptionName.MulticastInterface, localAddress.GetAddressBytes());
        socket.Bind(new IPEndPoint(localAddress, 0));
        return new UdpClient { Client = socket };
    }

    private static void AddResponseRecords(byte[] packet, DacpDnsRecords records)
    {
        IReadOnlyList<DnsResourceRecord> resourceRecords;
        try
        {
            resourceRecords = DnsPacketReader.ReadResourceRecords(packet);
        }
        catch (FormatException)
        {
            return;
        }

        foreach (var record in resourceRecords)
        {
            switch (record.Type)
            {
                case 12 when string.Equals(record.Name, DacpServiceType, StringComparison.OrdinalIgnoreCase):
                    if (TryReadNameAt(packet, record.DataOffset, out var serviceName))
                    {
                        records.ServiceNames.Add(serviceName);
                    }

                    break;
                case 33:
                    if (record.Data.Length >= 7)
                    {
                        var port = BinaryPrimitives.ReadUInt16BigEndian(record.Data.AsSpan(4, 2));
                        if (TryReadNameAt(packet, record.DataOffset + 6, out var target))
                        {
                            records.Srv[record.Name] = new SrvRecord(target, port);
                        }
                    }

                    break;
                case 16:
                    records.Txt[record.Name] = ParseTxt(record.Data);
                    break;
                case 1:
                    if (record.Data.Length == 4)
                    {
                        records.A[record.Name] = new IPAddress(record.Data);
                    }

                    break;
            }
        }
    }

    private static bool TryReadNameAt(byte[] packet, int offset, out string name)
    {
        try
        {
            name = DnsPacketReader.ReadNameAt(packet, offset);
            return true;
        }
        catch (FormatException)
        {
            name = string.Empty;
            return false;
        }
    }

    private static bool TryFindEndpoint(
        DacpRemoteControlSession session,
        DacpDnsRecords records,
        out DacpRemoteEndpoint? endpoint)
    {
        foreach (var serviceName in records.ServiceNames
                     .Concat(records.Srv.Keys)
                     .Concat(records.Txt.Keys)
                     .Distinct(StringComparer.OrdinalIgnoreCase))
        {
            if (!MatchesDacpSession(serviceName, records.Txt.GetValueOrDefault(serviceName), session.DacpId))
            {
                continue;
            }

            if (!records.Srv.TryGetValue(serviceName, out var srv))
            {
                continue;
            }

            if (!records.A.TryGetValue(srv.Target, out var address)
                && !IPAddress.TryParse(session.RemoteIp, out address))
            {
                continue;
            }

            endpoint = new DacpRemoteEndpoint(address, srv.Port, serviceName);
            return true;
        }

        endpoint = null;
        return false;
    }

    private static bool MatchesDacpSession(
        string serviceName,
        IReadOnlyDictionary<string, string>? txt,
        string dacpId)
    {
        if (txt is not null)
        {
            foreach (var key in new[] { "dacp-id", "dbid", "db-id" })
            {
                if (txt.TryGetValue(key, out var value)
                    && string.Equals(NormalizeDacpId(value), NormalizeDacpId(dacpId), StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }
        }

        return NormalizeDacpId(serviceName).Contains(NormalizeDacpId(dacpId), StringComparison.OrdinalIgnoreCase);
    }

    private static Dictionary<string, string> ParseTxt(byte[] data)
    {
        var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var offset = 0;
        while (offset < data.Length)
        {
            var length = data[offset++];
            if (length == 0 || offset + length > data.Length)
            {
                break;
            }

            var text = Encoding.UTF8.GetString(data, offset, length);
            offset += length;
            var equals = text.IndexOf('=');
            if (equals <= 0)
            {
                result[text] = string.Empty;
            }
            else
            {
                result[text[..equals]] = text[(equals + 1)..];
            }
        }

        return result;
    }

    private static string NormalizeDacpId(string value)
    {
        var builder = new StringBuilder(value.Length);
        foreach (var character in value)
        {
            if (Uri.IsHexDigit(character))
            {
                builder.Append(char.ToUpperInvariant(character));
            }
        }

        return builder.ToString();
    }

    private sealed class DacpDnsRecords
    {
        public HashSet<string> ServiceNames { get; } = new(StringComparer.OrdinalIgnoreCase);

        public Dictionary<string, SrvRecord> Srv { get; } = new(StringComparer.OrdinalIgnoreCase);

        public Dictionary<string, IReadOnlyDictionary<string, string>> Txt { get; } = new(StringComparer.OrdinalIgnoreCase);

        public Dictionary<string, IPAddress> A { get; } = new(StringComparer.OrdinalIgnoreCase);
    }

    private sealed record SrvRecord(string Target, int Port);
}
