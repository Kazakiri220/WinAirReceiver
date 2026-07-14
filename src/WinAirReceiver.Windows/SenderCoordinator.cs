// SPDX-License-Identifier: GPL-3.0-or-later

using WinAirReceiver.Audio;
using WinAirReceiver.Sender;
using WinAirReceiver.Windows.Audio;

namespace WinAirReceiver.Windows;

internal enum SenderCoordinatorState
{
    Stopped,
    Connecting,
    Streaming,
    Faulted
}

internal sealed record SenderCoordinatorStatus(
    SenderCoordinatorState State,
    string? TargetName,
    string? LastError)
{
    public static SenderCoordinatorStatus Stopped { get; } = new(SenderCoordinatorState.Stopped, null, null);
}

internal sealed class SenderCoordinator : IAsyncDisposable
{
    private readonly object gate = new();
    private CancellationTokenSource? cancellation;
    private Task? runTask;
    private SenderCoordinatorStatus status = SenderCoordinatorStatus.Stopped;
    private int disposed;

    public event EventHandler? StatusChanged;

    public SenderCoordinatorStatus Status
    {
        get
        {
            lock (gate)
            {
                return status;
            }
        }
    }

    public async Task StartAsync(
        RaopDiscoveredTarget target,
        string configDirectory,
        bool encrypted,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(target);
        ObjectDisposedException.ThrowIf(Volatile.Read(ref disposed) != 0, this);
        await StopAsync().ConfigureAwait(false);

        var runCancellation = new CancellationTokenSource();
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        lock (gate)
        {
            cancellation = runCancellation;
            status = new SenderCoordinatorStatus(SenderCoordinatorState.Connecting, target.DisplayName, null);
            runTask = RunAsync(target, configDirectory, encrypted, runCancellation.Token, started);
        }

        OnStatusChanged();
        try
        {
            await started.Task.WaitAsync(cancellationToken).ConfigureAwait(false);
        }
        catch
        {
            runCancellation.Cancel();
            throw;
        }
    }

    public async Task StopAsync()
    {
        CancellationTokenSource? cancellationToStop;
        Task? taskToWait;
        lock (gate)
        {
            cancellationToStop = cancellation;
            taskToWait = runTask;
        }

        cancellationToStop?.Cancel();
        if (taskToWait is not null)
        {
            try
            {
                await taskToWait.ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
            }
        }

        lock (gate)
        {
            if (ReferenceEquals(cancellation, cancellationToStop))
            {
                cancellation = null;
                runTask = null;
                status = SenderCoordinatorStatus.Stopped;
            }
        }

        cancellationToStop?.Dispose();
        OnStatusChanged();
    }

    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref disposed, 1) != 0)
        {
            return;
        }

        await StopAsync().ConfigureAwait(false);
    }

    private async Task RunAsync(
        RaopDiscoveredTarget target,
        string configDirectory,
        bool encrypted,
        CancellationToken cancellationToken,
        TaskCompletionSource started)
    {
        using var logger = new WindowsStructuredLogger(configDirectory);
        await using var source = new WasapiLoopbackAudioSource(logger);
        await using var sender = new RaopSenderClient(
            new RaopSenderTarget(target.Address, target.RtspPort),
            logger,
            options: new RaopSenderClientOptions(
                EncryptAudio: encrypted,
                SendAppleChallenge: encrypted));

        try
        {
            await sender.ConnectAsync(cancellationToken).ConfigureAwait(false);
            SetStatus(new SenderCoordinatorStatus(SenderCoordinatorState.Streaming, target.DisplayName, null));
            started.TrySetResult();

            PcmToRaopResampler? resampler = null;
            await foreach (var input in source.ReadFramesAsync(cancellationToken).ConfigureAwait(false))
            {
                resampler ??= new PcmToRaopResampler(input.Format);
                var output = resampler.Process(input);
                if (output is not null)
                {
                    await sender.SendPcmAsync(output.InterleavedBytes, cancellationToken).ConfigureAwait(false);
                }
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            started.TrySetCanceled(cancellationToken);
        }
        catch (Exception ex)
        {
            started.TrySetException(ex);
            SetStatus(new SenderCoordinatorStatus(SenderCoordinatorState.Faulted, target.DisplayName, ex.Message));
            logger.Log("error", WinAirReceiver.Diagnostics.LogStages.Sender, "windows_sender_failed", new Dictionary<string, object?>
            {
                ["exceptionType"] = ex.GetType().Name,
                ["message"] = ex.Message
            }, remoteIp: target.Address.ToString());
        }
        finally
        {
            if (!cancellationToken.IsCancellationRequested && Status.State == SenderCoordinatorState.Streaming)
            {
                SetStatus(new SenderCoordinatorStatus(
                    SenderCoordinatorState.Faulted,
                    target.DisplayName,
                    "The loopback capture stream ended unexpectedly."));
            }
        }
    }

    private void SetStatus(SenderCoordinatorStatus newStatus)
    {
        lock (gate)
        {
            status = newStatus;
        }

        OnStatusChanged();
    }

    private void OnStatusChanged()
    {
        StatusChanged?.Invoke(this, EventArgs.Empty);
    }
}
