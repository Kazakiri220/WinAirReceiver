// SPDX-License-Identifier: GPL-3.0-or-later

using System.Buffers.Binary;
using System.Net;
using System.Net.Sockets;
using WinAirReceiver.Mdns;

namespace WinAirReceiver.Sender;

public sealed record RaopDiscoveredTarget(
    string InstanceName,
    string DisplayName,
    IPAddress Address,
    int RtspPort,
    IReadOnlyDictionary<string, string> Txt);

public sealed class RaopSenderTargetBrowser
{
    private const string ServiceType = "_raop._tcp.local.";
    private static readonly IPAddress MulticastAddress = IPAddress.Parse(ReceiverDefaults.MdnsMulticastAddress);
    private static readonly IPEndPoint MulticastEndpoint = new(MulticastAddress, ReceiverDefaults.MdnsPort);
    private static readonly TimeSpan QueryTimeout = TimeSpan.FromMilliseconds(1500);

    public async Task<IReadOnlyList<RaopDiscoveredTarget>> DiscoverAsync(
        IPAddress localAddress,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(localAddress);
        if (localAddress.AddressFamily != AddressFamily.InterNetwork)
        {
            return Array.Empty<RaopDiscoveredTarget>();
        }

        using var client = CreateClient(localAddress);
        var query = DnsQueryPacketWriter.CreateQuestion(ServiceType, type: 12, @class: 0x8001);
        await client.SendAsync(query, MulticastEndpoint, cancellationToken).ConfigureAwait(false);

        var records = new TargetDnsRecords();
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(QueryTimeout);
        while (!timeout.IsCancellationRequested)
        {
            try
            {
                var response = await client.ReceiveAsync(timeout.Token).ConfigureAwait(false);
                AddResponseRecords(response.Buffer, records);
            }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
                break;
            }
        }

        return CreateTargets(records);
    }

    internal static IReadOnlyList<RaopDiscoveredTarget> ParseResponsesForTest(params byte[][] packets)
    {
        var records = new TargetDnsRecords();
        foreach (var packet in packets)
        {
            AddResponseRecords(packet, records);
        }

        return CreateTargets(records);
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

    private static void AddResponseRecords(byte[] packet, TargetDnsRecords records)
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
                case 12 when string.Equals(record.Name, ServiceType, StringComparison.OrdinalIgnoreCase):
                    if (TryReadNameAt(packet, record.DataOffset, out var serviceName))
                    {
                        records.ServiceNames.Add(serviceName);
                    }

                    break;
                case 33 when record.Data.Length >= 7:
                    var port = BinaryPrimitives.ReadUInt16BigEndian(record.Data.AsSpan(4, 2));
                    if (port > 0 && TryReadNameAt(packet, record.DataOffset + 6, out var target))
                    {
                        records.Srv[record.Name] = new SrvRecord(target, port);
                    }

                    break;
                case 16:
                    records.Txt[record.Name] = ParseTxt(record.Data);
                    break;
                case 1 when record.Data.Length == 4:
                    records.Addresses[record.Name] = new IPAddress(record.Data);
                    break;
                case 28 when record.Data.Length == 16:
                    records.Addresses.TryAdd(record.Name, new IPAddress(record.Data));
                    break;
            }
        }
    }

    private static IReadOnlyList<RaopDiscoveredTarget> CreateTargets(TargetDnsRecords records)
    {
        var targets = new List<RaopDiscoveredTarget>();
        foreach (var serviceName in records.ServiceNames
                     .Concat(records.Srv.Keys)
                     .Where(static name => name.EndsWith(ServiceType, StringComparison.OrdinalIgnoreCase))
                     .Distinct(StringComparer.OrdinalIgnoreCase))
        {
            if (!records.Srv.TryGetValue(serviceName, out var srv)
                || !records.Addresses.TryGetValue(srv.Target, out var address))
            {
                continue;
            }

            var txt = records.Txt.GetValueOrDefault(serviceName)
                ?? new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            targets.Add(new RaopDiscoveredTarget(
                serviceName,
                GetDisplayName(serviceName),
                address,
                srv.Port,
                txt));
        }

        return targets
            .OrderBy(static target => target.DisplayName, StringComparer.CurrentCultureIgnoreCase)
            .ThenBy(static target => target.Address.ToString(), StringComparer.Ordinal)
            .ToArray();
    }

    private static string GetDisplayName(string serviceName)
    {
        var suffixIndex = serviceName.IndexOf("._raop._tcp.", StringComparison.OrdinalIgnoreCase);
        var instance = suffixIndex > 0 ? serviceName[..suffixIndex] : serviceName.TrimEnd('.');
        var separator = instance.IndexOf('@');
        return separator >= 0 && separator + 1 < instance.Length ? instance[(separator + 1)..] : instance;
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

    private static IReadOnlyDictionary<string, string> ParseTxt(byte[] data)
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

            var text = System.Text.Encoding.UTF8.GetString(data, offset, length);
            offset += length;
            var separator = text.IndexOf('=');
            result[separator > 0 ? text[..separator] : text] = separator > 0 ? text[(separator + 1)..] : string.Empty;
        }

        return result;
    }

    private sealed class TargetDnsRecords
    {
        public HashSet<string> ServiceNames { get; } = new(StringComparer.OrdinalIgnoreCase);

        public Dictionary<string, SrvRecord> Srv { get; } = new(StringComparer.OrdinalIgnoreCase);

        public Dictionary<string, IReadOnlyDictionary<string, string>> Txt { get; } = new(StringComparer.OrdinalIgnoreCase);

        public Dictionary<string, IPAddress> Addresses { get; } = new(StringComparer.OrdinalIgnoreCase);
    }

    private sealed record SrvRecord(string Target, int Port);
}
