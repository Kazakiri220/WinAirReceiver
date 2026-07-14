// SPDX-License-Identifier: GPL-3.0-or-later

using System.Net.Sockets;
using System.Threading.Channels;
using WinAirReceiver.Diagnostics;

namespace WinAirReceiver.Integration;

public sealed class MqttEventPublisher : IAsyncDisposable
{
    private static readonly TimeSpan InitialReconnectDelay = TimeSpan.FromSeconds(1);
    private static readonly TimeSpan MaximumReconnectDelay = TimeSpan.FromSeconds(30);
    private readonly MqttClientOptions options;
    private readonly IStructuredLogger logger;
    private readonly Channel<MqttPublishMessage> messages = Channel.CreateBounded<MqttPublishMessage>(new BoundedChannelOptions(64)
    {
        FullMode = BoundedChannelFullMode.DropOldest,
        SingleReader = true,
        SingleWriter = false
    });
    private readonly CancellationTokenSource cancellation = new();
    private readonly Task runTask;
    private int disposed;

    public MqttEventPublisher(MqttClientOptions options, IStructuredLogger logger)
    {
        this.options = options ?? throw new ArgumentNullException(nameof(options));
        this.logger = logger ?? throw new ArgumentNullException(nameof(logger));
        runTask = RunAsync(cancellation.Token);
    }

    public bool TryPublish(string topic, ReadOnlySpan<byte> payload)
    {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref disposed) != 0, this);
        return messages.Writer.TryWrite(new MqttPublishMessage(topic, payload.ToArray()));
    }

    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref disposed, 1) != 0)
        {
            return;
        }

        messages.Writer.TryComplete();
        cancellation.Cancel();
        try
        {
            await runTask.ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
        }

        cancellation.Dispose();
    }

    private async Task RunAsync(CancellationToken cancellationToken)
    {
        MqttQos0Client? client = null;
        MqttPublishMessage? pending = null;
        var reconnectDelay = InitialReconnectDelay;
        try
        {
            while (!cancellationToken.IsCancellationRequested)
            {
                try
                {
                    if (pending is null && client?.IsConnected == true)
                    {
                        using var pingDeadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                        pingDeadline.CancelAfter(TimeSpan.FromSeconds(Math.Max(1, options.KeepAliveSeconds / 2.0)));
                        try
                        {
                            pending = await messages.Reader.ReadAsync(pingDeadline.Token).ConfigureAwait(false);
                        }
                        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
                        {
                            await client.PingAsync(cancellationToken).ConfigureAwait(false);
                            continue;
                        }
                    }

                    pending ??= await messages.Reader.ReadAsync(cancellationToken).ConfigureAwait(false);
                    client ??= new MqttQos0Client(options, logger);
                    await client.ConnectAsync(cancellationToken).ConfigureAwait(false);
                    await client.PublishAsync(pending.Topic, pending.Payload, cancellationToken).ConfigureAwait(false);
                    pending = null;
                    reconnectDelay = InitialReconnectDelay;
                }
                catch (Exception ex) when (ex is IOException
                    or SocketException
                    or InvalidOperationException
                    or ArgumentException
                    or OperationCanceledException)
                {
                    if (cancellationToken.IsCancellationRequested)
                    {
                        break;
                    }

                    logger.Log("warning", LogStages.Mqtt, "mqtt_publish_retry", new Dictionary<string, object?>
                    {
                        ["brokerPort"] = options.Port,
                        ["delaySeconds"] = reconnectDelay.TotalSeconds,
                        ["exceptionType"] = ex.GetType().Name,
                        ["message"] = ex.Message
                    });
                    if (client is not null)
                    {
                        await client.DisposeAsync().ConfigureAwait(false);
                        client = null;
                    }

                    await Task.Delay(reconnectDelay, cancellationToken).ConfigureAwait(false);
                    reconnectDelay = TimeSpan.FromSeconds(Math.Min(
                        MaximumReconnectDelay.TotalSeconds,
                        reconnectDelay.TotalSeconds * 2));
                }
            }
        }
        catch (ChannelClosedException)
        {
        }
        finally
        {
            if (client is not null)
            {
                await client.DisposeAsync().ConfigureAwait(false);
            }
        }
    }

    private sealed record MqttPublishMessage(string Topic, byte[] Payload);
}
