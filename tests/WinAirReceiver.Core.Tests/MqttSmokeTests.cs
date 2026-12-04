// SPDX-License-Identifier: GPL-3.0-or-later

using System.Net;
using System.Net.Sockets;
using WinAirReceiver.Integration;

namespace WinAirReceiver.Core.Tests;

internal static class MqttSmokeTests
{
    public static bool EncodesMqtt311PacketsAndRemainingLengths()
    {
        byte[] expectedConnect =
        [
            0x10, 0x0d,
            0x00, 0x04, 0x4d, 0x51, 0x54, 0x54,
            0x04, 0x02, 0x00, 0x1e,
            0x00, 0x01, 0x61
        ];
        byte[] expectedPublish = [0x30, 0x05, 0x00, 0x01, 0x78, 0x01, 0x02];

        return MqttPacketEncoder.CreateConnect("a", 30).SequenceEqual(expectedConnect)
            && MqttPacketEncoder.CreatePublish("x", new byte[] { 0x01, 0x02 }).SequenceEqual(expectedPublish)
            && MqttPacketEncoder.EncodeRemainingLength(127).SequenceEqual(new byte[] { 0x7f })
            && MqttPacketEncoder.EncodeRemainingLength(128).SequenceEqual(new byte[] { 0x80, 0x01 })
            && MqttPacketEncoder.EncodeRemainingLength(16_384).SequenceEqual(new byte[] { 0x80, 0x80, 0x01 })
            && MqttPacketEncoder.EncodeRemainingLength(MqttPacketEncoder.MaximumRemainingLength)
                .SequenceEqual(new byte[] { 0xff, 0xff, 0xff, 0x7f });
    }

    public static async Task<bool> PublishesQos0ToFakeBrokerAsync()
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        using var cancellation = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var brokerTask = RunFakeBrokerAsync(listener, cancellation.Token);
        var logger = new TestStructuredLogger();

        await using var client = new MqttQos0Client(
            new MqttClientOptions("127.0.0.1", port, "test-client", "user", "secret", 30),
            logger);
        try
        {
            await client.ConnectAsync(cancellation.Token).ConfigureAwait(false);
            await client.PublishAsync("winaireceiver/test/state", new byte[] { 0x7b, 0x7d }, cancellation.Token).ConfigureAwait(false);
            await client.PingAsync(cancellation.Token).ConfigureAwait(false);
            await client.DisconnectAsync(cancellation.Token).ConfigureAwait(false);
            var packets = await brokerTask.ConfigureAwait(false);

            return packets.Count == 4
                && packets[0][0] == 0x10
                && packets[1][0] == 0x30
                && packets[1].AsSpan().IndexOf("winaireceiver/test/state"u8) >= 0
                && packets[1].AsSpan().EndsWith(new byte[] { 0x7b, 0x7d })
                && packets[2].SequenceEqual(MqttPacketEncoder.CreatePingRequest())
                && packets[3].SequenceEqual(MqttPacketEncoder.CreateDisconnect())
                && !logger.Events.Any(static e => e.Details.Values.Any(value => Equals(value, "secret")));
        }
        finally
        {
            listener.Stop();
            cancellation.Cancel();
        }
    }

    private static async Task<IReadOnlyList<byte[]>> RunFakeBrokerAsync(TcpListener listener, CancellationToken cancellationToken)
    {
        using var client = await listener.AcceptTcpClientAsync(cancellationToken).ConfigureAwait(false);
        await using var stream = client.GetStream();
        var packets = new List<byte[]>();
        packets.Add(await ReadPacketAsync(stream, cancellationToken).ConfigureAwait(false));
        await stream.WriteAsync(new byte[] { 0x20, 0x02, 0x00, 0x00 }, cancellationToken).ConfigureAwait(false);
        await stream.FlushAsync(cancellationToken).ConfigureAwait(false);
        packets.Add(await ReadPacketAsync(stream, cancellationToken).ConfigureAwait(false));
        packets.Add(await ReadPacketAsync(stream, cancellationToken).ConfigureAwait(false));
        await stream.WriteAsync(new byte[] { 0xd0, 0x00 }, cancellationToken).ConfigureAwait(false);
        await stream.FlushAsync(cancellationToken).ConfigureAwait(false);
        packets.Add(await ReadPacketAsync(stream, cancellationToken).ConfigureAwait(false));
        return packets;
    }

    private static async Task<byte[]> ReadPacketAsync(NetworkStream stream, CancellationToken cancellationToken)
    {
        var fixedHeader = new byte[1];
        await stream.ReadExactlyAsync(fixedHeader, cancellationToken).ConfigureAwait(false);
        var remainingLengthBytes = new List<byte>(4);
        var multiplier = 1;
        var remainingLength = 0;
        while (true)
        {
            var encoded = new byte[1];
            await stream.ReadExactlyAsync(encoded, cancellationToken).ConfigureAwait(false);
            remainingLengthBytes.Add(encoded[0]);
            remainingLength += (encoded[0] & 0x7f) * multiplier;
            if ((encoded[0] & 0x80) == 0)
            {
                break;
            }

            multiplier *= 128;
        }

        var body = new byte[remainingLength];
        await stream.ReadExactlyAsync(body, cancellationToken).ConfigureAwait(false);
        return fixedHeader.Concat(remainingLengthBytes).Concat(body).ToArray();
    }
}
