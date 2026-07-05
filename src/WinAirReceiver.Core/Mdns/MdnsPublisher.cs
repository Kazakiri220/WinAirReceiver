// SPDX-License-Identifier: GPL-3.0-or-later

using System.Net;
using System.Net.Sockets;
using WinAirReceiver.Diagnostics;

namespace WinAirReceiver.Mdns;

public sealed class MdnsPublisher : IAsyncDisposable
{
    private static readonly IPAddress MulticastAddress = IPAddress.Parse(ReceiverDefaults.MdnsMulticastAddress);
    private static readonly IPEndPoint MulticastEndpoint = new(MulticastAddress, ReceiverDefaults.MdnsPort);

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
        using var client = CreateClient();
        udpClient = client;

        logger.Log("information", LogStages.Discovery, "mdns_started", new Dictionary<string, object?>
        {
            ["address"] = profile.Address.ToString(),
            ["multicast"] = MulticastEndpoint.ToString(),
            ["serviceType"] = profile.ServiceType,
            ["instanceName"] = profile.InstanceName,
            ["hostName"] = profile.HostFullName,
            ["rtspPort"] = profile.RtspPort
        });

        await AnnounceAsync(client, cancellationToken).ConfigureAwait(false);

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
            await client.SendAsync(response.AsMemory(), MulticastEndpoint, cancellationToken).ConfigureAwait(false);
            logger.Log("information", LogStages.Discovery, "mdns_response_sent", new Dictionary<string, object?>
            {
                ["remoteIp"] = result.RemoteEndPoint.Address.ToString(),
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

    private UdpClient CreateClient()
    {
        var socket = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp)
        {
            ExclusiveAddressUse = false
        };
        socket.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, true);
        socket.SetSocketOption(SocketOptionLevel.IP, SocketOptionName.MulticastTimeToLive, 255);
        socket.SetSocketOption(SocketOptionLevel.IP, SocketOptionName.MulticastLoopback, false);
        socket.Bind(new IPEndPoint(IPAddress.Any, ReceiverDefaults.MdnsPort));

        var option = new MulticastOption(MulticastAddress, profile.Address);
        socket.SetSocketOption(SocketOptionLevel.IP, SocketOptionName.AddMembership, option);
        socket.SetSocketOption(SocketOptionLevel.IP, SocketOptionName.MulticastInterface, profile.Address.GetAddressBytes());

        return new UdpClient { Client = socket };
    }

    private async Task AnnounceAsync(UdpClient client, CancellationToken cancellationToken)
    {
        var response = BuildResponse();
        for (var i = 0; i < 3; i++)
        {
            await client.SendAsync(response.AsMemory(), MulticastEndpoint, cancellationToken).ConfigureAwait(false);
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
        foreach (var question in questions)
        {
            var name = Normalize(question.Name);
            var type = question.Type;
            if (type is 12 or 33 or 16 or 1 or 255)
            {
                if (name == Normalize(profile.ServiceType)
                    || name == Normalize(profile.InstanceName)
                    || name == Normalize(profile.HostFullName))
                {
                    return true;
                }
            }
        }

        return false;
    }

    internal byte[] BuildResponseForTest() => BuildResponse();

    private byte[] BuildResponse()
    {
        var writer = new DnsPacketWriter();
        writer.AddPtr(profile.ServiceType, profile.InstanceName, ttl: 4500);
        writer.AddSrv(profile.InstanceName, checked((ushort)profile.RtspPort), profile.HostFullName, ttl: 120);
        writer.AddTxt(profile.InstanceName, profile.TxtRecords, ttl: 4500);
        writer.AddA(profile.HostFullName, profile.Address, ttl: 120);
        return writer.ToArray();
    }

    private static string Normalize(string value)
    {
        return value.TrimEnd('.').ToLowerInvariant() + ".";
    }
}
