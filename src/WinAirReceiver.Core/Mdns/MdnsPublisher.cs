// SPDX-License-Identifier: GPL-3.0-or-later

using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using WinAirReceiver.Diagnostics;

namespace WinAirReceiver.Mdns;

public sealed class MdnsPublisher : IAsyncDisposable
{
    private static readonly IPAddress Ipv4MulticastAddress = IPAddress.Parse(ReceiverDefaults.MdnsMulticastAddress);
    private static readonly IPAddress Ipv6MulticastAddress = IPAddress.Parse(ReceiverDefaults.MdnsIpv6MulticastAddress);

    private readonly MdnsServiceProfile profile;
    private readonly IStructuredLogger logger;
    private UdpClient? udpClient;

    public MdnsPublisher(MdnsServiceProfile profile, IStructuredLogger logger)
    {
        this.profile = profile;
        this.logger = logger;
    }

    public async Task RunAsync(CancellationToken cancellationToken)
    {
        using var client = CreateClient(out var multicastEndpoint, out var interfaceIndex);
        udpClient = client;

        logger.Log("information", LogStages.Discovery, "mdns_started", new Dictionary<string, object?>
        {
            ["address"] = profile.Address.ToString(),
            ["addressFamily"] = profile.Address.AddressFamily.ToString(),
            ["multicast"] = multicastEndpoint.ToString(),
            ["interfaceIndex"] = interfaceIndex,
            ["serviceType"] = profile.ServiceType,
            ["instanceName"] = profile.InstanceName,
            ["hostName"] = profile.HostFullName,
            ["port"] = profile.RtspPort,
            ["requiresPassword"] = profile.RequiresPassword
        });

        await AnnounceAsync(client, multicastEndpoint, cancellationToken).ConfigureAwait(false);

        while (!cancellationToken.IsCancellationRequested)
        {
            UdpReceiveResult result;
            try
            {
                result = await client.ReceiveAsync(cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                break;
            }
            catch (ObjectDisposedException)
            {
                break;
            }
            catch (SocketException ex)
            {
                logger.Log("error", LogStages.Discovery, "mdns_receive_failed", new Dictionary<string, object?>
                {
                    ["socketError"] = ex.SocketErrorCode.ToString(),
                    ["message"] = ex.Message
                });
                continue;
            }

            IReadOnlyList<DnsQuestion> questions;
            try
            {
                questions = DnsPacketReader.ReadQuestions(result.Buffer);
            }
            catch (FormatException ex)
            {
                logger.Log("warning", LogStages.Discovery, "mdns_query_parse_failed", new Dictionary<string, object?>
                {
                    ["remoteIp"] = result.RemoteEndPoint.Address.ToString(),
                    ["message"] = ex.Message
                });
                continue;
            }

            if (!ShouldRespond(questions))
            {
                continue;
            }

            var response = BuildResponse();
            var responseEndpoint = GetResponseEndpoint(questions, result.RemoteEndPoint, multicastEndpoint);
            await client.SendAsync(response.AsMemory(), responseEndpoint, cancellationToken).ConfigureAwait(false);
            logger.Log("information", LogStages.Discovery, "mdns_response_sent", new Dictionary<string, object?>
            {
                ["remoteIp"] = result.RemoteEndPoint.Address.ToString(),
                ["responseMode"] = responseEndpoint.Equals(multicastEndpoint) ? "multicast" : "unicast",
                ["questionCount"] = questions.Count,
                ["questionNames"] = questions.Select(static q => q.Name).ToArray(),
                ["questionTypes"] = questions.Select(static q => q.Type).ToArray(),
                ["questionClasses"] = questions.Select(static q => q.Class).ToArray(),
                ["bytes"] = response.Length
            });
        }
    }

    public ValueTask DisposeAsync()
    {
        udpClient?.Dispose();
        udpClient = null;
        return ValueTask.CompletedTask;
    }

    private UdpClient CreateClient(out IPEndPoint multicastEndpoint, out long? interfaceIndex)
    {
        if (profile.Address.AddressFamily == AddressFamily.InterNetwork)
        {
            interfaceIndex = null;
            multicastEndpoint = CreateMulticastEndpoint(interfaceIndex);
            return CreateIpv4Client();
        }

        if (profile.Address.AddressFamily == AddressFamily.InterNetworkV6)
        {
            interfaceIndex = ResolveIpv6InterfaceIndex();
            multicastEndpoint = CreateMulticastEndpoint(interfaceIndex);
            return CreateIpv6Client(interfaceIndex.Value);
        }

        throw new InvalidOperationException($"Unsupported mDNS address family: {profile.Address.AddressFamily}.");
    }

    private UdpClient CreateIpv4Client()
    {
        var socket = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp)
        {
            ExclusiveAddressUse = false
        };
        socket.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, true);
        socket.SetSocketOption(SocketOptionLevel.IP, SocketOptionName.MulticastTimeToLive, 255);
        socket.SetSocketOption(SocketOptionLevel.IP, SocketOptionName.MulticastLoopback, false);
        socket.Bind(new IPEndPoint(IPAddress.Any, ReceiverDefaults.MdnsPort));

        var option = new MulticastOption(Ipv4MulticastAddress, profile.Address);
        socket.SetSocketOption(SocketOptionLevel.IP, SocketOptionName.AddMembership, option);
        socket.SetSocketOption(SocketOptionLevel.IP, SocketOptionName.MulticastInterface, profile.Address.GetAddressBytes());

        return new UdpClient { Client = socket };
    }

    private UdpClient CreateIpv6Client(long interfaceIndex)
    {
        if (interfaceIndex <= 0 || interfaceIndex > int.MaxValue)
        {
            throw new InvalidOperationException($"Invalid IPv6 mDNS interface index: {interfaceIndex}.");
        }

        var socket = new Socket(AddressFamily.InterNetworkV6, SocketType.Dgram, ProtocolType.Udp)
        {
            ExclusiveAddressUse = false,
            DualMode = false
        };
        socket.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, true);
        socket.SetSocketOption(SocketOptionLevel.IPv6, SocketOptionName.MulticastTimeToLive, 255);
        socket.SetSocketOption(SocketOptionLevel.IPv6, SocketOptionName.MulticastLoopback, false);
        socket.Bind(new IPEndPoint(IPAddress.IPv6Any, ReceiverDefaults.MdnsPort));

        socket.SetSocketOption(
            SocketOptionLevel.IPv6,
            SocketOptionName.AddMembership,
            new IPv6MulticastOption(Ipv6MulticastAddress, interfaceIndex));
        socket.SetSocketOption(SocketOptionLevel.IPv6, SocketOptionName.MulticastInterface, checked((int)interfaceIndex));

        return new UdpClient { Client = socket };
    }

    private async Task AnnounceAsync(UdpClient client, IPEndPoint multicastEndpoint, CancellationToken cancellationToken)
    {
        var response = BuildResponse();
        for (var i = 0; i < 3; i++)
        {
            await client.SendAsync(response.AsMemory(), multicastEndpoint, cancellationToken).ConfigureAwait(false);
            logger.Log("information", LogStages.Discovery, "mdns_announcement_sent", new Dictionary<string, object?>
            {
                ["attempt"] = i + 1,
                ["bytes"] = response.Length
            });

            if (i < 2)
            {
                await Task.Delay(TimeSpan.FromMilliseconds(750), cancellationToken).ConfigureAwait(false);
            }
        }
    }

    private bool ShouldRespond(IReadOnlyList<DnsQuestion> questions)
    {
        return questions.Any(QuestionMatchesProfile);
    }

    internal byte[] BuildResponseForTest() => BuildResponse();

    internal IPEndPoint MulticastEndpointForTest() => CreateMulticastEndpoint(ResolveInterfaceIndexForEndpoint());

    internal bool ShouldRespondForTest(params DnsQuestion[] questions) => ShouldRespond(questions);

    internal IPEndPoint ResponseEndpointForTest(IPEndPoint remoteEndpoint, params DnsQuestion[] questions)
    {
        return GetResponseEndpoint(questions, remoteEndpoint, CreateMulticastEndpoint(ResolveInterfaceIndexForEndpoint()));
    }

    private byte[] BuildResponse()
    {
        var writer = new DnsPacketWriter();
        writer.AddPtr(profile.ServiceType, profile.InstanceName, ttl: 4500);
        writer.AddSrv(profile.InstanceName, checked((ushort)profile.RtspPort), profile.HostFullName, ttl: 120);
        writer.AddTxt(profile.InstanceName, profile.TxtRecords, ttl: 4500);
        writer.AddAddress(profile.HostFullName, profile.Address, ttl: 120);
        return writer.ToArray();
    }

    private static string Normalize(string value)
    {
        return value.TrimEnd('.').ToLowerInvariant() + ".";
    }

    private bool QuestionMatchesProfile(DnsQuestion question)
    {
        var name = Normalize(question.Name);
        return question.Type is 12 or 33 or 16 or 1 or 28 or 255
            && (name == Normalize(profile.ServiceType)
                || name == Normalize(profile.InstanceName)
                || name == Normalize(profile.HostFullName));
    }

    private IPEndPoint GetResponseEndpoint(
        IReadOnlyList<DnsQuestion> questions,
        IPEndPoint remoteEndpoint,
        IPEndPoint multicastEndpoint)
    {
        return questions.Any(question => QuestionMatchesProfile(question) && (question.Class & 0x8000) != 0)
            ? remoteEndpoint
            : multicastEndpoint;
    }

    private IPEndPoint CreateMulticastEndpoint(long? interfaceIndex)
    {
        if (profile.Address.AddressFamily == AddressFamily.InterNetwork)
        {
            return new IPEndPoint(Ipv4MulticastAddress, ReceiverDefaults.MdnsPort);
        }

        if (profile.Address.AddressFamily == AddressFamily.InterNetworkV6)
        {
            var address = IPAddress.Parse(ReceiverDefaults.MdnsIpv6MulticastAddress);
            address.ScopeId = interfaceIndex ?? ResolveIpv6InterfaceIndex();
            return new IPEndPoint(address, ReceiverDefaults.MdnsPort);
        }

        throw new InvalidOperationException($"Unsupported mDNS address family: {profile.Address.AddressFamily}.");
    }

    private long? ResolveInterfaceIndexForEndpoint()
    {
        return profile.Address.AddressFamily == AddressFamily.InterNetworkV6
            ? ResolveIpv6InterfaceIndex()
            : null;
    }

    private long ResolveIpv6InterfaceIndex()
    {
        if (profile.InterfaceIndex is > 0)
        {
            return profile.InterfaceIndex.Value;
        }

        if (profile.Address.ScopeId > 0)
        {
            return profile.Address.ScopeId;
        }

        var interfaceIndex = FindIpv6InterfaceIndex(profile.Address);
        if (interfaceIndex is > 0)
        {
            return interfaceIndex.Value;
        }

        throw new InvalidOperationException("IPv6 mDNS requires an interface index. Use a scoped IPv6 interface address or set MdnsServiceProfile.InterfaceIndex.");
    }

    private static long? FindIpv6InterfaceIndex(IPAddress address)
    {
        foreach (var networkInterface in NetworkInterface.GetAllNetworkInterfaces())
        {
            IPInterfaceProperties properties;
            try
            {
                properties = networkInterface.GetIPProperties();
            }
            catch (NetworkInformationException)
            {
                continue;
            }

            var hasAddress = properties.UnicastAddresses.Any(unicast => SameAddressBytes(unicast.Address, address));
            if (!hasAddress)
            {
                continue;
            }

            try
            {
                return properties.GetIPv6Properties().Index;
            }
            catch (NetworkInformationException)
            {
                return null;
            }
        }

        return null;
    }

    private static bool SameAddressBytes(IPAddress left, IPAddress right)
    {
        return left.AddressFamily == right.AddressFamily
            && left.GetAddressBytes().SequenceEqual(right.GetAddressBytes());
    }
}
