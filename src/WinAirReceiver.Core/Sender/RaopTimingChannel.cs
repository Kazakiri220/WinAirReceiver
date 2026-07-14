// SPDX-License-Identifier: GPL-3.0-or-later

using System.Net;
using System.Net.Sockets;
using WinAirReceiver.Diagnostics;

namespace WinAirReceiver.Sender;

internal sealed class RaopTimingChannel : IAsyncDisposable
{
    private static readonly TimeSpan SyncInterval = TimeSpan.FromSeconds(1);
    private readonly UdpClient controlClient;
    private readonly UdpClient timingClient;
    private readonly IPEndPoint controlEndpoint;
    private readonly RaopSenderSession session;
    private readonly RaopNtpClock ntpClock;
    private readonly IStructuredLogger logger;
    private readonly CancellationTokenSource cancellation = new();
    private Task? syncTask;
    private Task? timingTask;
    private Task? controlTask;

    public RaopTimingChannel(
        UdpClient controlClient,
        UdpClient timingClient,
        IPAddress targetAddress,
        RaopSenderSession session,
        RaopNtpClock ntpClock,
        IStructuredLogger logger)
    {
        this.controlClient = controlClient;
        this.timingClient = timingClient;
        controlEndpoint = new IPEndPoint(targetAddress, session.ControlPort);
        this.session = session;
        this.ntpClock = ntpClock;
        this.logger = logger;
    }

    public void Start()
    {
        if (syncTask is not null)
        {
            return;
        }

        syncTask = RunSyncLoopAsync(cancellation.Token);
        timingTask = RunTimingLoopAsync(cancellation.Token);
        controlTask = RunControlLoopAsync(cancellation.Token);
    }

    public async ValueTask DisposeAsync()
    {
        cancellation.Cancel();
        var tasks = new[] { syncTask, timingTask, controlTask }.Where(static task => task is not null).Cast<Task>().ToArray();
        if (tasks.Length > 0)
        {
            try
            {
                await Task.WhenAll(tasks).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
            }
        }

        cancellation.Dispose();
    }

    private async Task RunSyncLoopAsync(CancellationToken cancellationToken)
    {
        try
        {
            await SendSyncAsync(marker: true, cancellationToken).ConfigureAwait(false);
            using var timer = new PeriodicTimer(SyncInterval);
            while (await timer.WaitForNextTickAsync(cancellationToken).ConfigureAwait(false))
            {
                await SendSyncAsync(marker: false, cancellationToken).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
        }
        catch (Exception ex) when (ex is SocketException or InvalidOperationException or ObjectDisposedException)
        {
            LogFailure("raop_sender_sync_failed", ex);
        }
    }

    private async Task SendSyncAsync(bool marker, CancellationToken cancellationToken)
    {
        var packet = RaopTimingPacketEncoder.CreateSyncPacket(
            marker,
            session.NextRtpTimestamp,
            session.AudioLatencyFrames,
            ntpClock.GetTimestamp());
        await controlClient.SendAsync(packet, controlEndpoint, cancellationToken).ConfigureAwait(false);
    }

    private async Task RunTimingLoopAsync(CancellationToken cancellationToken)
    {
        try
        {
            while (!cancellationToken.IsCancellationRequested)
            {
                var request = await timingClient.ReceiveAsync(cancellationToken).ConfigureAwait(false);
                var receiveTimestamp = ntpClock.GetTimestamp();
                if (!RaopTimingPacketEncoder.TryCreateTimingResponse(
                        request.Buffer,
                        receiveTimestamp,
                        ntpClock.GetTimestamp(),
                        out var response)
                    || response is null)
                {
                    logger.Log("warning", LogStages.Sender, "raop_sender_timing_request_ignored", new Dictionary<string, object?>
                    {
                        ["bytes"] = request.Buffer.Length
                    }, remoteIp: request.RemoteEndPoint.Address.ToString());
                    continue;
                }

                await timingClient.SendAsync(response, request.RemoteEndPoint, cancellationToken).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
        }
        catch (Exception ex) when (ex is SocketException or InvalidOperationException or ObjectDisposedException)
        {
            LogFailure("raop_sender_timing_failed", ex);
        }
    }

    private async Task RunControlLoopAsync(CancellationToken cancellationToken)
    {
        try
        {
            while (!cancellationToken.IsCancellationRequested)
            {
                var packet = await controlClient.ReceiveAsync(cancellationToken).ConfigureAwait(false);
                try
                {
                    await HandleControlPacketAsync(packet, cancellationToken).ConfigureAwait(false);
                }
                catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
                {
                    logger.Log("warning", LogStages.Sender, "raop_sender_control_packet_failed", new Dictionary<string, object?>
                    {
                        ["bytes"] = packet.Buffer.Length,
                        ["message"] = ex.Message
                    }, remoteIp: packet.RemoteEndPoint.Address.ToString());
                }
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
        }
        catch (Exception ex) when (ex is SocketException or InvalidOperationException or ObjectDisposedException)
        {
            LogFailure("raop_sender_control_receive_failed", ex);
        }
    }

    private async Task HandleControlPacketAsync(UdpReceiveResult packet, CancellationToken cancellationToken)
    {
        var payloadType = packet.Buffer.Length >= 2 ? packet.Buffer[1] & 0x7f : -1;
        if (payloadType != 85)
        {
            return;
        }

        if (!packet.RemoteEndPoint.Equals(controlEndpoint))
        {
            logger.Log("warning", LogStages.Sender, "raop_sender_retransmit_request_ignored", new Dictionary<string, object?>
            {
                ["bytes"] = packet.Buffer.Length,
                ["reason"] = "unexpected_endpoint"
            }, remoteIp: packet.RemoteEndPoint.Address.ToString());
            return;
        }

        if (!RaopRetransmitPacketCodec.TryParseRequest(
                packet.Buffer,
                session.PacketHistory.Capacity,
                out var request))
        {
            logger.Log("warning", LogStages.Sender, "raop_sender_retransmit_request_ignored", new Dictionary<string, object?>
            {
                ["bytes"] = packet.Buffer.Length,
                ["reason"] = "invalid_request"
            }, remoteIp: packet.RemoteEndPoint.Address.ToString());
            return;
        }

        var serviced = 0;
        for (var index = 0; index < request.PacketCount; index++)
        {
            var sequenceNumber = unchecked((ushort)(request.FirstSequenceNumber + index));
            if (!session.PacketHistory.TryGet(sequenceNumber, out var audioPacket) || audioPacket is null)
            {
                continue;
            }

            var reply = RaopRetransmitPacketCodec.CreateReply(audioPacket);
            await controlClient.SendAsync(reply, controlEndpoint, cancellationToken).ConfigureAwait(false);
            serviced++;
        }

        logger.Log("information", LogStages.Sender, "raop_sender_retransmit_request_received", new Dictionary<string, object?>
        {
            ["firstSequenceNumber"] = request.FirstSequenceNumber,
            ["requestedPackets"] = request.PacketCount,
            ["servicedPackets"] = serviced,
            ["missingPackets"] = request.PacketCount - serviced
        }, remoteIp: packet.RemoteEndPoint.Address.ToString());
    }

    private void LogFailure(string eventName, Exception ex)
    {
        logger.Log("warning", LogStages.Sender, eventName, new Dictionary<string, object?>
        {
            ["message"] = ex.Message
        }, remoteIp: controlEndpoint.Address.ToString());
    }
}
