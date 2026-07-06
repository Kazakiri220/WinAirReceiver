// SPDX-License-Identifier: GPL-3.0-or-later

using System.Net;
using System.Net.Sockets;
using WinAirReceiver.Audio;
using WinAirReceiver.Configuration;
using WinAirReceiver.Diagnostics;
using WinAirReceiver.Mdns;
using WinAirReceiver.Network;
using WinAirReceiver.Playback;
using WinAirReceiver.Raop;
using WinAirReceiver.Rtsp;

namespace WinAirReceiver.Windows;

internal sealed class ReceiverHost : INowPlayingSink, IDisposable
{
    private readonly object gate = new();
    private ReceiverRuntime? runtime;
    private Task? runTask;
    private NowPlayingState nowPlaying = NowPlayingState.Empty;
    private bool disposed;

    public event EventHandler? StateChanged;

    public event EventHandler? NowPlayingChanged;

    public ReceiverHostState State { get; private set; } = ReceiverHostState.Stopped;

    public string? LastError { get; private set; }

    public string? LogPath { get; private set; }

    public IPAddress? LocalAddress { get; private set; }

    public NowPlayingState NowPlaying
    {
        get
        {
            lock (gate)
            {
                return nowPlaying.Snapshot();
            }
        }
    }

    public async Task StartAsync(ReceiverOptions options)
    {
        ThrowIfDisposed();

        lock (gate)
        {
            if (runtime is not null || State is ReceiverHostState.Starting or ReceiverHostState.Running or ReceiverHostState.Stopping)
            {
                return;
            }

            State = ReceiverHostState.Starting;
            LastError = null;
            LocalAddress = null;
            LogPath = null;
            nowPlaying = NowPlayingState.Empty;
        }

        OnStateChanged();
        OnNowPlayingChanged();

        ReceiverRuntime? createdRuntime = null;
        try
        {
            createdRuntime = CreateRuntime(options);
            lock (gate)
            {
                runtime = createdRuntime;
                runTask = RunRuntimeAsync(createdRuntime);
                State = ReceiverHostState.Running;
                LogPath = createdRuntime.Logger.LogPath;
                LocalAddress = createdRuntime.LocalAddress;
            }

            OnStateChanged();
            await Task.CompletedTask.ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is ArgumentException or FormatException or InvalidOperationException or FileNotFoundException or System.ComponentModel.Win32Exception or IOException)
        {
            if (createdRuntime is not null)
            {
                await createdRuntime.DisposeAsync().ConfigureAwait(false);
            }

            lock (gate)
            {
                runtime = null;
                runTask = null;
                State = ReceiverHostState.Faulted;
                LastError = ex.Message;
            }

            OnStateChanged();
        }
    }

    public async Task StopAsync()
    {
        ReceiverRuntime? runtimeToStop;
        Task? taskToWait;
        lock (gate)
        {
            runtimeToStop = runtime;
            taskToWait = runTask;
            if (runtimeToStop is null)
            {
                if (State == ReceiverHostState.Faulted)
                {
                    State = ReceiverHostState.Stopped;
                    LastError = null;
                    OnStateChanged();
                }

                return;
            }

            State = ReceiverHostState.Stopping;
        }

        OnStateChanged();
        runtimeToStop.Cancellation.Cancel();

        if (taskToWait is not null)
        {
            await taskToWait.ConfigureAwait(false);
        }
    }

    public void Dispose()
    {
        if (disposed)
        {
            return;
        }

        disposed = true;
        StopAsync().GetAwaiter().GetResult();
    }

    private ReceiverRuntime CreateRuntime(ReceiverOptions options)
    {
        var configDirectory = string.IsNullOrWhiteSpace(options.ConfigDirectory)
            ? WindowsReceiverSettingsStore.GetDefaultConfigDirectory()
            : options.ConfigDirectory;
        Directory.CreateDirectory(configDirectory);

        var logger = new WindowsStructuredLogger(configDirectory);
        try
        {
            var candidates = NetworkInterfaceSelector.GetCandidates(options.InterfaceAddress);
            foreach (var candidate in candidates)
            {
                logger.Log("information", LogStages.Environment, "network_interface", new Dictionary<string, object?>
                {
                    ["name"] = candidate.InterfaceName,
                    ["description"] = candidate.InterfaceDescription,
                    ["id"] = candidate.InterfaceId,
                    ["address"] = candidate.Address.ToString(),
                    ["selected"] = candidate.IsSelected,
                    ["reason"] = candidate.Reason
                });
            }

            var localAddress = candidates.First(static c => c.IsSelected).Address;
            var deviceId = NetworkInterfaceSelector.GetStableDeviceId(localAddress);
            var mdnsProfile = MdnsServiceProfile.Create(deviceId, options.ReceiverName, localAddress, options.RtspPort);

            BcryptAppleChallengeResponder? appleChallengeResponder = null;
            BcryptRaopAesKeyDecryptor? aesKeyDecryptor = null;
            if (!string.IsNullOrWhiteSpace(options.RaopKeyFile))
            {
                var keyPath = Path.GetFullPath(options.RaopKeyFile);
                var keyBlob = RaopPrivateKeyLoader.LoadBase64KeyBlobFile(keyPath);
                appleChallengeResponder = new BcryptAppleChallengeResponder(localAddress, deviceId, keyBlob);
                aesKeyDecryptor = new BcryptRaopAesKeyDecryptor(keyBlob);
                logger.Log("information", LogStages.Startup, "raop_key_loaded", new Dictionary<string, object?>
                {
                    ["keyFile"] = keyPath,
                    ["bytes"] = keyBlob.Length
                });
            }
            else
            {
                logger.Log("warning", LogStages.Startup, "raop_key_not_configured", new Dictionary<string, object?>
                {
                    ["impact"] = "Apple-Challenge requests cannot receive Apple-Response; iPhone may report unable to connect."
                });
            }

            IPcmAudioSink? audioSink = null;
            if (OperatingSystem.IsWindows())
            {
                audioSink = new WasapiSharedAudioSink(
                    logger,
                    new WasapiSharedAudioSinkOptions
                    {
                        OutputDeviceId = options.AudioOutputDeviceId,
                        FollowDefaultOutputDevice = options.FollowDefaultAudioOutputDevice
                    });
                logger.Log("information", LogStages.Startup, "audio_playback_sink_configured", new Dictionary<string, object?>
                {
                    ["sink"] = audioSink.Name,
                    ["mode"] = options.FollowDefaultAudioOutputDevice ? "wasapi_shared_default_render" : "wasapi_shared_selected_render",
                    ["audioOutputDeviceId"] = options.AudioOutputDeviceId,
                    ["followDefaultAudioOutputDevice"] = options.FollowDefaultAudioOutputDevice
                });
            }

            var mdnsPublisher = new MdnsPublisher(mdnsProfile, logger);
            var rtspServer = new RtspServer(localAddress, options.RtspPort, logger, appleChallengeResponder, aesKeyDecryptor, audioSink, this);

            logger.Log("information", LogStages.Startup, "windows_receiver_startup", new Dictionary<string, object?>
            {
                ["receiverName"] = options.ReceiverName,
                ["deviceId"] = deviceId,
                ["rtspPort"] = options.RtspPort,
                ["interfaceAddress"] = localAddress.ToString(),
                ["configDirectory"] = configDirectory,
                ["logPath"] = logger.LogPath,
                ["instanceName"] = mdnsProfile.InstanceName,
                ["hostName"] = mdnsProfile.HostFullName,
                ["appleChallengeResponder"] = appleChallengeResponder is not null,
                ["raopAesKeyDecryptor"] = aesKeyDecryptor is not null,
                ["pcmAudioSink"] = audioSink?.Name,
                ["nowPlayingSink"] = true,
                ["audioOutputDeviceId"] = options.AudioOutputDeviceId,
                ["followDefaultAudioOutputDevice"] = options.FollowDefaultAudioOutputDevice
            });

            return new ReceiverRuntime(
                localAddress,
                logger,
                mdnsPublisher,
                rtspServer,
                appleChallengeResponder,
                aesKeyDecryptor,
                audioSink);
        }
        catch
        {
            logger.Dispose();
            throw;
        }
    }

    private async Task RunRuntimeAsync(ReceiverRuntime runningRuntime)
    {
        Exception? failure = null;
        try
        {
            await Task.WhenAll(
                runningRuntime.MdnsPublisher.RunAsync(runningRuntime.Cancellation.Token),
                runningRuntime.RtspServer.RunAsync(runningRuntime.Cancellation.Token)).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (runningRuntime.Cancellation.IsCancellationRequested)
        {
        }
        catch (Exception ex) when (ex is SocketException or IOException or InvalidOperationException or ObjectDisposedException or System.ComponentModel.Win32Exception)
        {
            failure = ex;
            runningRuntime.Logger.Log("error", LogStages.Startup, "windows_receiver_failed", new Dictionary<string, object?>
            {
                ["message"] = ex.Message
            });
        }
        finally
        {
            await runningRuntime.DisposeAsync().ConfigureAwait(false);

            lock (gate)
            {
                if (ReferenceEquals(runtime, runningRuntime))
                {
                    runtime = null;
                    runTask = null;
                    State = failure is null ? ReceiverHostState.Stopped : ReceiverHostState.Faulted;
                    LastError = failure?.Message;
                    LocalAddress = null;
                    nowPlaying = NowPlayingState.Empty;
                }
            }

            OnStateChanged();
            OnNowPlayingChanged();
        }
    }

    public void UpdateMetadata(NowPlayingMetadata metadata)
    {
        UpdateNowPlaying(state => state.WithMetadata(metadata, DateTimeOffset.Now));
    }

    public void UpdateArtwork(string mimeType, byte[] bytes)
    {
        UpdateNowPlaying(state => state.WithArtwork(mimeType, bytes, DateTimeOffset.Now));
    }

    public void UpdateProgress(NowPlayingProgress progress)
    {
        UpdateNowPlaying(state => state.WithProgress(progress, DateTimeOffset.Now));
    }

    public void UpdateVolume(NowPlayingVolume volume)
    {
        UpdateNowPlaying(state => state.WithVolume(volume, DateTimeOffset.Now));
    }

    public void Reset()
    {
        lock (gate)
        {
            nowPlaying = NowPlayingState.Empty;
        }

        OnNowPlayingChanged();
    }

    private void ThrowIfDisposed()
    {
        ObjectDisposedException.ThrowIf(disposed, this);
    }

    private void OnStateChanged()
    {
        StateChanged?.Invoke(this, EventArgs.Empty);
    }

    private void OnNowPlayingChanged()
    {
        NowPlayingChanged?.Invoke(this, EventArgs.Empty);
    }

    private void UpdateNowPlaying(Func<NowPlayingState, NowPlayingState> update)
    {
        lock (gate)
        {
            if (disposed)
            {
                return;
            }

            nowPlaying = update(nowPlaying);
        }

        OnNowPlayingChanged();
    }

    private sealed class ReceiverRuntime : IAsyncDisposable
    {
        public ReceiverRuntime(
            IPAddress localAddress,
            WindowsStructuredLogger logger,
            MdnsPublisher mdnsPublisher,
            RtspServer rtspServer,
            BcryptAppleChallengeResponder? appleChallengeResponder,
            BcryptRaopAesKeyDecryptor? aesKeyDecryptor,
            IPcmAudioSink? audioSink)
        {
            LocalAddress = localAddress;
            Logger = logger;
            MdnsPublisher = mdnsPublisher;
            RtspServer = rtspServer;
            AppleChallengeResponder = appleChallengeResponder;
            AesKeyDecryptor = aesKeyDecryptor;
            AudioSink = audioSink;
        }

        public IPAddress LocalAddress { get; }

        public CancellationTokenSource Cancellation { get; } = new();

        public WindowsStructuredLogger Logger { get; }

        public MdnsPublisher MdnsPublisher { get; }

        public RtspServer RtspServer { get; }

        public BcryptAppleChallengeResponder? AppleChallengeResponder { get; }

        public BcryptRaopAesKeyDecryptor? AesKeyDecryptor { get; }

        public IPcmAudioSink? AudioSink { get; }

        public async ValueTask DisposeAsync()
        {
            Cancellation.Cancel();
            await MdnsPublisher.DisposeAsync().ConfigureAwait(false);
            AudioSink?.Dispose();
            AppleChallengeResponder?.Dispose();
            AesKeyDecryptor?.Dispose();
            Cancellation.Dispose();
            Logger.Dispose();
        }
    }
}
