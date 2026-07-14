// SPDX-License-Identifier: GPL-3.0-or-later

using System.Text;
using System.Text.Json;
using WinAirReceiver.Control;
using WinAirReceiver.Diagnostics;
using WinAirReceiver.Integration;
using WinAirReceiver.Playback;

namespace WinAirReceiver.Windows;

internal sealed class MqttEventBridge : IAsyncDisposable
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);
    private readonly object gate = new();
    private readonly System.Threading.Timer coalesceTimer;
    private MqttEventPublisher? publisher;
    private WindowsStructuredLogger? logger;
    private string? baseTopic;
    private PendingMessage? pendingNowPlaying;
    private byte[]? lastStatePayload;
    private int disposed;

    public MqttEventBridge()
    {
        coalesceTimer = new System.Threading.Timer(_ => PublishPendingNowPlaying(), null, Timeout.Infinite, Timeout.Infinite);
    }

    public async Task ConfigureAsync(WindowsReceiverSettings settings)
    {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref disposed) != 0, this);
        await ReleasePublisherAsync().ConfigureAwait(false);
        if (!settings.MqttEnabled || string.IsNullOrWhiteSpace(settings.MqttBrokerHost))
        {
            return;
        }

        var createdLogger = new WindowsStructuredLogger(settings.ConfigDirectory);
        try
        {
            var options = new MqttClientOptions(
                settings.MqttBrokerHost,
                settings.MqttBrokerPort,
                ClientId: CreateClientId(),
                Username: settings.MqttUsername,
                Password: settings.MqttPassword);
            var createdPublisher = new MqttEventPublisher(options, createdLogger);
            lock (gate)
            {
                logger = createdLogger;
                publisher = createdPublisher;
                baseTopic = settings.MqttTopicPrefix + "/" + NormalizeTopicSegment(settings.ReceiverName);
                lastStatePayload = null;
            }
        }
        catch
        {
            createdLogger.Dispose();
            throw;
        }
    }

    public void PublishState(ReceiverHostState state, DacpRemoteControlStatus remoteControl)
    {
        var payload = SerializeRedacted(new
        {
            state = state.ToString().ToLowerInvariant(),
            running = state == ReceiverHostState.Running,
            faulted = state == ReceiverHostState.Faulted,
            senderConnected = remoteControl.HasSession
        });

        lock (gate)
        {
            if (lastStatePayload is not null && lastStatePayload.SequenceEqual(payload))
            {
                return;
            }

            lastStatePayload = payload;
            TryPublishLocked("state", payload);
        }
    }

    public void PublishNowPlaying(NowPlayingState state)
    {
        var nowPlayingPayload = SerializeRedacted(new
        {
            state.Title,
            state.Artist,
            state.Album,
            state.Genre,
            state.Composer,
            positionSeconds = state.Progress?.Position.TotalSeconds,
            durationSeconds = state.Progress?.Duration.TotalSeconds,
            hasArtwork = state.ArtworkByteCount > 0
        });
        var volumePayload = SerializeRedacted(new
        {
            decibels = state.Volume?.Decibels,
            muted = state.Volume?.Muted
        });

        lock (gate)
        {
            pendingNowPlaying = new PendingMessage(nowPlayingPayload, volumePayload);
            coalesceTimer.Change(TimeSpan.FromMilliseconds(250), Timeout.InfiniteTimeSpan);
        }
    }

    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref disposed, 1) != 0)
        {
            return;
        }

        coalesceTimer.Dispose();
        await ReleasePublisherAsync().ConfigureAwait(false);
    }

    private void PublishPendingNowPlaying()
    {
        lock (gate)
        {
            if (pendingNowPlaying is not { } pending)
            {
                return;
            }

            pendingNowPlaying = null;
            TryPublishLocked("nowplaying", pending.NowPlayingPayload);
            TryPublishLocked("volume", pending.VolumePayload);
        }
    }

    private void TryPublishLocked(string suffix, byte[] payload)
    {
        if (publisher is null || baseTopic is null)
        {
            return;
        }

        _ = publisher.TryPublish(baseTopic + "/" + suffix, payload);
    }

    private async Task ReleasePublisherAsync()
    {
        MqttEventPublisher? publisherToDispose;
        WindowsStructuredLogger? loggerToDispose;
        lock (gate)
        {
            publisherToDispose = publisher;
            loggerToDispose = logger;
            publisher = null;
            logger = null;
            baseTopic = null;
            pendingNowPlaying = null;
            lastStatePayload = null;
            coalesceTimer.Change(Timeout.Infinite, Timeout.Infinite);
        }

        if (publisherToDispose is not null)
        {
            await publisherToDispose.DisposeAsync().ConfigureAwait(false);
        }

        loggerToDispose?.Dispose();
    }

    private static byte[] SerializeRedacted(object value)
    {
        var json = JsonSerializer.Serialize(value, JsonOptions);
        return Encoding.UTF8.GetBytes(JsonLineLogFormatter.RedactJsonLine(json));
    }

    private static string NormalizeTopicSegment(string value)
    {
        return Uri.EscapeDataString(value.Trim()).Replace("%2F", "-", StringComparison.OrdinalIgnoreCase);
    }

    private static string CreateClientId()
    {
        return "WinAirReceiver-" + Environment.ProcessId.ToString(System.Globalization.CultureInfo.InvariantCulture);
    }

    private sealed record PendingMessage(byte[] NowPlayingPayload, byte[] VolumePayload);
}
