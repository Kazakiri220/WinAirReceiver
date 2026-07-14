// SPDX-License-Identifier: GPL-3.0-or-later

using System.Net.Sockets;
using WinAirReceiver.Diagnostics;

namespace WinAirReceiver.Integration;

public sealed record MqttClientOptions(
    string Host,
    int Port = 1883,
    string ClientId = "WinAirReceiver",
    string? Username = null,
    string? Password = null,
    ushort KeepAliveSeconds = 30);

public sealed class MqttQos0Client : IAsyncDisposable
{
    private static readonly TimeSpan OperationTimeout = TimeSpan.FromSeconds(10);
    private readonly MqttClientOptions options;
    private readonly IStructuredLogger logger;
    private readonly SemaphoreSlim sendGate = new(1, 1);
    private TcpClient? client;
    private NetworkStream? stream;
    private int disposed;

    public MqttQos0Client(MqttClientOptions options, IStructuredLogger logger)
    {
        this.options = ValidateOptions(options);
        this.logger = logger ?? throw new ArgumentNullException(nameof(logger));
    }

    public bool IsConnected => client?.Connected == true && stream is not null;

    public async Task ConnectAsync(CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref disposed) != 0, this);
        if (IsConnected)
        {
            return;
        }

        ReleaseConnection();
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(OperationTimeout);
        var createdClient = new TcpClient { NoDelay = true };
        try
        {
            await createdClient.ConnectAsync(options.Host, options.Port, timeout.Token).ConfigureAwait(false);
            var createdStream = createdClient.GetStream();
            var connect = MqttPacketEncoder.CreateConnect(
                options.ClientId,
                options.KeepAliveSeconds,
                options.Username,
                options.Password);
            await createdStream.WriteAsync(connect, timeout.Token).ConfigureAwait(false);
            await createdStream.FlushAsync(timeout.Token).ConfigureAwait(false);
            var connAck = new byte[4];
            await createdStream.ReadExactlyAsync(connAck, timeout.Token).ConfigureAwait(false);
            if (!connAck.AsSpan().SequenceEqual(new byte[] { 0x20, 0x02, 0x00, 0x00 }))
            {
                throw new InvalidOperationException("MQTT broker rejected CONNECT or returned an invalid CONNACK.");
            }

            client = createdClient;
            stream = createdStream;
            createdClient = null!;
            logger.Log("information", LogStages.Mqtt, "mqtt_connected", new Dictionary<string, object?>
            {
                ["brokerPort"] = options.Port,
                ["usernameConfigured"] = options.Username is not null
            });
        }
        catch
        {
            createdClient?.Dispose();
            ReleaseConnection();
            throw;
        }
    }

    public Task PublishAsync(string topic, ReadOnlyMemory<byte> payload, CancellationToken cancellationToken = default)
    {
        return SendAsync(MqttPacketEncoder.CreatePublish(topic, payload.Span), cancellationToken);
    }

    public async Task PingAsync(CancellationToken cancellationToken = default)
    {
        var currentStream = stream ?? throw new InvalidOperationException("MQTT client is not connected.");
        await sendGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(OperationTimeout);
            await currentStream.WriteAsync(MqttPacketEncoder.CreatePingRequest(), timeout.Token).ConfigureAwait(false);
            await currentStream.FlushAsync(timeout.Token).ConfigureAwait(false);
            var response = new byte[2];
            await currentStream.ReadExactlyAsync(response, timeout.Token).ConfigureAwait(false);
            if (!response.AsSpan().SequenceEqual(new byte[] { 0xd0, 0x00 }))
            {
                throw new InvalidOperationException("MQTT broker returned an invalid PINGRESP.");
            }
        }
        catch
        {
            ReleaseConnection();
            throw;
        }
        finally
        {
            sendGate.Release();
        }
    }

    public async Task DisconnectAsync(CancellationToken cancellationToken = default)
    {
        if (stream is not null)
        {
            try
            {
                await SendAsync(MqttPacketEncoder.CreateDisconnect(), cancellationToken).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is IOException or SocketException or InvalidOperationException or ObjectDisposedException)
            {
            }
        }

        ReleaseConnection();
    }

    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref disposed, 1) != 0)
        {
            return;
        }

        await DisconnectAsync().ConfigureAwait(false);
        sendGate.Dispose();
    }

    private async Task SendAsync(ReadOnlyMemory<byte> packet, CancellationToken cancellationToken)
    {
        var currentStream = stream ?? throw new InvalidOperationException("MQTT client is not connected.");
        await sendGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(OperationTimeout);
            await currentStream.WriteAsync(packet, timeout.Token).ConfigureAwait(false);
            await currentStream.FlushAsync(timeout.Token).ConfigureAwait(false);
        }
        catch
        {
            ReleaseConnection();
            throw;
        }
        finally
        {
            sendGate.Release();
        }
    }

    private void ReleaseConnection()
    {
        stream?.Dispose();
        client?.Dispose();
        stream = null;
        client = null;
    }

    private static MqttClientOptions ValidateOptions(MqttClientOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        if (string.IsNullOrWhiteSpace(options.Host))
        {
            throw new ArgumentException("MQTT broker host is required.", nameof(options));
        }

        if (options.Port is < 1 or > 65_535)
        {
            throw new ArgumentOutOfRangeException(nameof(options), "MQTT broker port must be between 1 and 65535.");
        }

        _ = MqttPacketEncoder.CreateConnect(
            options.ClientId,
            options.KeepAliveSeconds,
            options.Username,
            options.Password);
        return options;
    }
}
