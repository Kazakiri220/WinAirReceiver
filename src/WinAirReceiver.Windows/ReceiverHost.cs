// SPDX-License-Identifier: GPL-3.0-or-later

using System.Net;
using System.Net.Sockets;
using WinAirReceiver.Audio;
using WinAirReceiver.Configuration;
using WinAirReceiver.Control;
using WinAirReceiver.Diagnostics;
using WinAirReceiver.Http;
using WinAirReceiver.Mdns;
using WinAirReceiver.Network;
using WinAirReceiver.Playback;
using WinAirReceiver.Raop;
using WinAirReceiver.Rtsp;
using WinAirReceiver.Windows.FileReceive;

namespace WinAirReceiver.Windows;

internal sealed class ReceiverHost : INowPlayingSink, IDisposable
{
    private readonly object gate = new();
    private readonly IFileExchangeProvider? fileExchangeProvider;
    private readonly WavStreamRecorder wavRecorder = new();
    private ReceiverRuntime? runtime;
    private Task? runTask;
    private ControllablePcmAudioSink? controllableAudioSink;
    private double localLinearGain = 1.0;
    private bool localMuted;
    private NowPlayingState nowPlaying = NowPlayingState.Empty;
    private DacpRemoteControlStatus remoteControlStatus = DacpRemoteControlStatus.Empty;
    private DateTimeOffset? lastRtpDataActivityAt;
    private PipelineMetricsRecorder? pipelineMetrics;
    private ReceivedFileInfo? lastReceivedFile;
    private bool disposed;

    public ReceiverHost(IFileExchangeProvider? fileExchangeProvider = null)
    {
        this.fileExchangeProvider = fileExchangeProvider;
        wavRecorder.StatusChanged += (_, _) => RecordingStatusChanged?.Invoke(this, EventArgs.Empty);
    }

    internal IFileExchangeProvider? FileExchangeProvider => fileExchangeProvider;

    public event EventHandler? StateChanged;

    public event EventHandler? FileReceived;

    public ReceivedFileInfo? LastReceivedFile
    {
        get
        {
            lock (gate)
            {
                return lastReceivedFile;
            }
        }
    }

    public event EventHandler? NowPlayingChanged;

    public event EventHandler? RemoteControlChanged;

    public event EventHandler? RecordingStatusChanged;

    public WavRecordingStatus RecordingStatus => wavRecorder.GetStatus();

    public void SetLocalPlaybackVolume(int volumePercent, bool muted)
    {
        double gain;
        bool isMuted;
        ControllablePcmAudioSink? sink;
        lock (gate)
        {
            if (disposed)
            {
                return;
            }

            localLinearGain = Math.Clamp(volumePercent, 0, 100) / 100.0;
            localMuted = muted;
            gain = localLinearGain;
            isMuted = localMuted;
            sink = controllableAudioSink;
        }

        sink?.SetLocalVolume(gain, isMuted);
    }

    public WavRecordingStatus StartRecording(string outputDirectory)
    {
        ThrowIfDisposed();
        return wavRecorder.Start(outputDirectory);
    }

    public WavRecordingStatus StopRecording()
    {
        return wavRecorder.Stop();
    }

    public ReceiverHostState State { get; private set; } = ReceiverHostState.Stopped;

    public string? LastError { get; private set; }

    public string? LogPath { get; private set; }

    public IPAddress? LocalAddress { get; private set; }

    public DateTimeOffset? LastRtpDataActivityAt
    {
        get
        {
            lock (gate)
            {
                return lastRtpDataActivityAt;
            }
        }
    }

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

    public DacpRemoteControlStatus RemoteControlStatus
    {
        get
        {
            lock (gate)
            {
                return remoteControlStatus;
            }
        }
    }

    public PipelineMetricsSnapshot CapturePipelineMetrics()
    {
        PipelineMetricsRecorder? recorder;
        lock (gate)
        {
            recorder = pipelineMetrics;
        }

        return recorder?.Capture(DateTimeOffset.UtcNow)
            ?? new PipelineMetricsSnapshot(DateTimeOffset.UtcNow, 0, 0, null, null, 0, 0);
    }

    public IReadOnlyList<PipelineMetricsSnapshot> GetPipelineMetricsHistory()
    {
        PipelineMetricsRecorder? recorder;
        lock (gate)
        {
            recorder = pipelineMetrics;
        }

        return recorder?.GetHistory() ?? Array.Empty<PipelineMetricsSnapshot>();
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
            remoteControlStatus = DacpRemoteControlStatus.Empty;
            lastRtpDataActivityAt = null;
            pipelineMetrics = null;
        }

        OnStateChanged();
        OnNowPlayingChanged();
        OnRemoteControlChanged();

        ReceiverRuntime? createdRuntime = null;
        try
        {
            createdRuntime = CreateRuntime(options);
            lock (gate)
            {
                runtime = createdRuntime;
                runTask = RunRuntimeAsync(createdRuntime);
                controllableAudioSink = createdRuntime.ControllableAudioSink;
                State = ReceiverHostState.Running;
                LogPath = createdRuntime.Logger.LogPath;
                LocalAddress = createdRuntime.LocalAddress;
                remoteControlStatus = createdRuntime.DacpRemoteControl.Status;
                pipelineMetrics = createdRuntime.PipelineMetrics;
            }

            OnStateChanged();
            OnRemoteControlChanged();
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
                remoteControlStatus = DacpRemoteControlStatus.Empty;
            }

            OnStateChanged();
            OnRemoteControlChanged();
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
        wavRecorder.Dispose();
    }

    public async Task<DacpRemoteControlResult> SendRemoteCommandAsync(
        DacpRemoteCommand command,
        CancellationToken cancellationToken = default)
    {
        ThrowIfDisposed();

        ReceiverRuntime? currentRuntime;
        lock (gate)
        {
            currentRuntime = runtime;
        }

        if (currentRuntime is null)
        {
            return DacpRemoteControlResult.Failed(command, "Receiver is not running.");
        }

        return await currentRuntime.DacpRemoteControl.SendCommandAsync(command, cancellationToken).ConfigureAwait(false);
    }

    public void LogStartupEvent(string level, string eventName, IReadOnlyDictionary<string, object?>? details = null)
    {
        LogEvent(level, LogStages.Startup, eventName, details);
    }

    public void LogEvent(
        string level,
        string stage,
        string eventName,
        IReadOnlyDictionary<string, object?>? details = null)
    {
        ThrowIfDisposed();

        ReceiverRuntime? currentRuntime;
        lock (gate)
        {
            currentRuntime = runtime;
        }

        currentRuntime?.Logger.Log(level, stage, eventName, details);
    }

    private void HandleRtspRuntimeActivity(RtspRuntimeActivity activity)
    {
        if (!string.Equals(activity.Kind, "rtp_data_packet", StringComparison.Ordinal))
        {
            return;
        }

        lock (gate)
        {
            if (disposed || runtime is null)
            {
                return;
            }

            lastRtpDataActivityAt = activity.Timestamp;
        }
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
            var networkSelection = NetworkInterfaceSelector.GetSelection(options.InterfaceAddress);
            foreach (var candidate in networkSelection.Candidates)
            {
                logger.Log("information", LogStages.Environment, "network_interface", new Dictionary<string, object?>
                {
                    ["name"] = candidate.InterfaceName,
                    ["description"] = candidate.InterfaceDescription,
                    ["id"] = candidate.InterfaceId,
                    ["address"] = candidate.Address.ToString(),
                    ["addressFamily"] = candidate.AddressFamily.ToString(),
                    ["interfaceIndex"] = candidate.InterfaceIndex,
                    ["selected"] = candidate.IsSelected,
                    ["reason"] = candidate.Reason
                });
            }

            var selectedCandidate = networkSelection.PrimaryCandidate;
            var localAddress = selectedCandidate.Address;
            var deviceId = NetworkInterfaceSelector.GetStableDeviceId(localAddress);
            var airPlayPasswordConfigured = !string.IsNullOrWhiteSpace(options.AirPlayPassword);
            var mdnsProfiles = networkSelection.AdvertisedCandidates
                .Select(candidate => MdnsServiceProfile.Create(
                    deviceId,
                    options.ReceiverName,
                    candidate.Address,
                    options.RtspPort,
                    requiresPassword: airPlayPasswordConfigured,
                    interfaceIndex: candidate.InterfaceIndex))
                .ToArray();
            var httpMdnsProfiles = options.LocalWebServiceEnabled
                ? networkSelection.AdvertisedCandidates
                    .Select(candidate => MdnsServiceProfile.CreateHttp(
                        deviceId,
                        options.ReceiverName,
                        candidate.Address,
                        options.HttpPort,
                        candidate.InterfaceIndex))
                    .ToArray()
                : [];

            logger.Log("information", LogStages.Startup, "network_selection", new Dictionary<string, object?>
            {
                ["automatic"] = networkSelection.IsAutomatic,
                ["multiInterface"] = networkSelection.IsMultiInterface,
                ["primaryAddress"] = localAddress.ToString(),
                ["primaryAddressFamily"] = localAddress.AddressFamily.ToString(),
                ["primaryInterfaceIndex"] = selectedCandidate.InterfaceIndex,
                ["rtspListenAddress"] = networkSelection.RtspListenAddress.ToString(),
                ["rtspListenAddressFamily"] = networkSelection.RtspListenAddress.AddressFamily.ToString(),
                ["advertisedAddressCount"] = mdnsProfiles.Length,
                ["httpAdvertisedAddressCount"] = httpMdnsProfiles.Length,
                ["advertisedAddresses"] = mdnsProfiles.Select(static profile => profile.Address.ToString()).ToArray(),
                ["advertisedAddressFamilies"] = mdnsProfiles.Select(static profile => profile.Address.AddressFamily.ToString()).ToArray()
            });

            var keyLoad = RaopPrivateKeyLoader.LoadConfiguredOrBundledKeyBlob(options.RaopKeyFile);
            BcryptAppleChallengeResponder? appleChallengeResponder = new(localAddress, deviceId, keyLoad.KeyBlob);
            BcryptRaopAesKeyDecryptor? aesKeyDecryptor = new(keyLoad.KeyBlob);
            logger.Log("information", LogStages.Startup, "raop_key_loaded", new Dictionary<string, object?>
            {
                ["raopKeySource"] = keyLoad.Source,
                ["bytes"] = keyLoad.Bytes,
                ["bundledRaopCompatibilityKey"] = keyLoad.BundledRaopCompatibilityKey
            });

            IPcmAudioSink? audioSink = null;
            ControllablePcmAudioSink? controllableSink = null;
            if (OperatingSystem.IsWindows())
            {
                var wasapiSink = new WasapiSharedAudioSink(
                    logger,
                    new WasapiSharedAudioSinkOptions
                    {
                        OutputDeviceId = options.AudioOutputDeviceId,
                        FollowDefaultOutputDevice = options.FollowDefaultAudioOutputDevice
                    });
                controllableSink = new ControllablePcmAudioSink(wasapiSink, wavRecorder);
                double initialGain;
                bool initialMuted;
                lock (gate)
                {
                    initialGain = localLinearGain;
                    initialMuted = localMuted;
                }

                controllableSink.SetLocalVolume(initialGain, initialMuted);
                audioSink = controllableSink;
                logger.Log("information", LogStages.Startup, "audio_playback_sink_configured", new Dictionary<string, object?>
                {
                    ["sink"] = audioSink.Name,
                    ["mode"] = options.FollowDefaultAudioOutputDevice ? "wasapi_shared_default_render" : "wasapi_shared_selected_render",
                    ["audioOutputDeviceId"] = options.AudioOutputDeviceId,
                    ["followDefaultAudioOutputDevice"] = options.FollowDefaultAudioOutputDevice
                });
            }

            var mdnsPublishers = mdnsProfiles
                .Concat(httpMdnsProfiles)
                .Select(profile => new MdnsPublisher(profile, logger))
                .ToArray();
            var dacpRemoteControl = new DacpRemoteControlService(localAddress, logger);
            dacpRemoteControl.StatusChanged += DacpRemoteControlStatusChanged;
            var requestAuthenticator = airPlayPasswordConfigured
                ? new RtspDigestAuthenticator(options.AirPlayPassword!, options.ReceiverName)
                : null;
            var metricsRecorder = new PipelineMetricsRecorder();
            IUploadHandler uploadHandler = DisabledUploadHandler.Instance;
            if (ShouldCreateUploadHandler(options.LocalWebServiceEnabled, options.FileUploadEnabled, fileExchangeProvider is not null))
            {
                uploadHandler = new ReceiveFolderUploadHandler(
                    options.ReceiveFolder ?? WindowsKnownFolders.GetDefaultReceiveFolder(),
                    logger,
                    options.MaxConcurrentUploads,
                    onFileReceived: HandleFileReceived);

                var cloudSyncWarning = ReceiveFolderUploadHandler.GetCloudSyncWarning(
                    options.ReceiveFolder ?? WindowsKnownFolders.GetDefaultReceiveFolder());
                if (!string.IsNullOrWhiteSpace(cloudSyncWarning))
                {
                    logger.Log("warning", LogStages.FileReceive, "receive_folder_cloud_sync_warning", new Dictionary<string, object?>
                    {
                        ["message"] = cloudSyncWarning
                    });
                }
            }

            var rtspServer = new RtspServer(
                networkSelection.RtspListenAddress,
                options.RtspPort,
                logger,
                appleChallengeResponder,
                aesKeyDecryptor,
                audioSink,
                this,
                dacpRemoteControl,
                requestAuthenticator,
                HandleRtspRuntimeActivity,
                pipelineMetricsSink: metricsRecorder);
            var httpServer = options.LocalWebServiceEnabled
                ? new HttpServer(
                    networkSelection.RtspListenAddress,
                    options.HttpPort,
                    logger,
                    uploadHandler,
                    options.FileUploadEnabled,
                    options.MaxUploadBytes,
                    statusProvider: new ReceiverLocalWebStatusProvider(this, options),
                    statusPageEnabled: options.StatusPageEnabled,
                    fileExchangeProvider: fileExchangeProvider,
                    shortcutPullEnabled: options.ShortcutPullEnabled,
                    shortcutPullKey: options.ShortcutPullKey)
                : null;

            logger.Log("information", LogStages.Startup, "windows_receiver_startup", new Dictionary<string, object?>
            {
                ["receiverName"] = options.ReceiverName,
                ["deviceId"] = deviceId,
                ["rtspPort"] = options.RtspPort,
                ["interfaceAddress"] = localAddress.ToString(),
                ["interfaceAddressFamily"] = localAddress.AddressFamily.ToString(),
                ["interfaceIndex"] = selectedCandidate.InterfaceIndex,
                ["rtspListenAddress"] = networkSelection.RtspListenAddress.ToString(),
                ["rtspListenAddressFamily"] = networkSelection.RtspListenAddress.AddressFamily.ToString(),
                ["httpPort"] = options.HttpPort,
                ["localWebServiceEnabled"] = options.LocalWebServiceEnabled,
                ["fileUploadEnabled"] = options.FileUploadEnabled,
                ["statusPageEnabled"] = options.StatusPageEnabled,
                ["maxUploadBytes"] = options.MaxUploadBytes,
                ["maxConcurrentUploads"] = options.MaxConcurrentUploads,
                ["multiInterface"] = networkSelection.IsMultiInterface,
                ["advertisedAddressCount"] = mdnsProfiles.Length,
                ["httpAdvertisedAddressCount"] = httpMdnsProfiles.Length,
                ["configDirectory"] = configDirectory,
                ["logPath"] = logger.LogPath,
                ["instanceName"] = mdnsProfiles[0].InstanceName,
                ["hostName"] = mdnsProfiles[0].HostFullName,
                ["appleChallengeResponder"] = appleChallengeResponder is not null,
                ["raopAesKeyDecryptor"] = aesKeyDecryptor is not null,
                ["raopKeySource"] = keyLoad.Source,
                ["bundledRaopCompatibilityKey"] = keyLoad.BundledRaopCompatibilityKey,
                ["airPlayPasswordConfigured"] = airPlayPasswordConfigured,
                ["pcmAudioSink"] = audioSink?.Name,
                ["nowPlayingSink"] = true,
                ["dacpRemoteControl"] = true,
                ["audioOutputDeviceId"] = options.AudioOutputDeviceId,
                ["followDefaultAudioOutputDevice"] = options.FollowDefaultAudioOutputDevice
            });

            return new ReceiverRuntime(
                localAddress,
                logger,
                mdnsPublishers,
                rtspServer,
                httpServer,
                appleChallengeResponder,
                aesKeyDecryptor,
                audioSink,
                controllableSink,
                dacpRemoteControl,
                metricsRecorder);
        }
        catch
        {
            logger.Dispose();
            throw;
        }
    }

    internal static bool ShouldCreateUploadHandler(
        bool localWebServiceEnabled,
        bool fileUploadEnabled,
        bool hasFileExchangeProvider)
    {
        return localWebServiceEnabled && (fileUploadEnabled || hasFileExchangeProvider);
    }

    private async Task RunRuntimeAsync(ReceiverRuntime runningRuntime)
    {
        Exception? failure = null;
        try
        {
            await Task.WhenAll(
                runningRuntime.MdnsPublishers
                    .Select(publisher => publisher.RunAsync(runningRuntime.Cancellation.Token))
                    .Append(runningRuntime.RtspServer.RunAsync(runningRuntime.Cancellation.Token))
                    .Concat(runningRuntime.HttpServer is null
                        ? []
                        : [runningRuntime.HttpServer.RunAsync(runningRuntime.Cancellation.Token)])).ConfigureAwait(false);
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
                    controllableAudioSink = null;
                    State = failure is null ? ReceiverHostState.Stopped : ReceiverHostState.Faulted;
                    LastError = failure?.Message;
                    LocalAddress = null;
                    nowPlaying = NowPlayingState.Empty;
                    remoteControlStatus = DacpRemoteControlStatus.Empty;
                    lastRtpDataActivityAt = null;
                }
            }

            OnStateChanged();
            OnNowPlayingChanged();
            OnRemoteControlChanged();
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

    internal void HandleFileReceived(ReceivedFileInfo receipt)
    {
        lock (gate)
        {
            lastReceivedFile = receipt;
        }

        FileReceived?.Invoke(this, EventArgs.Empty);
    }

    private void OnStateChanged()
    {
        StateChanged?.Invoke(this, EventArgs.Empty);
    }

    private void OnNowPlayingChanged()
    {
        NowPlayingChanged?.Invoke(this, EventArgs.Empty);
    }

    private void OnRemoteControlChanged()
    {
        RemoteControlChanged?.Invoke(this, EventArgs.Empty);
    }

    private void DacpRemoteControlStatusChanged(object? sender, EventArgs e)
    {
        if (sender is not DacpRemoteControlService dacpRemoteControl)
        {
            return;
        }

        lock (gate)
        {
            if (runtime is null || !ReferenceEquals(runtime.DacpRemoteControl, dacpRemoteControl))
            {
                return;
            }

            remoteControlStatus = dacpRemoteControl.Status;
        }

        OnRemoteControlChanged();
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

    private sealed class ReceiverLocalWebStatusProvider(ReceiverHost receiverHost, ReceiverOptions options) : ILocalWebStatusProvider
    {
        public LocalWebStatusSnapshot GetStatusSnapshot()
        {
            var nowPlaying = receiverHost.NowPlaying;
            var remoteControl = receiverHost.RemoteControlStatus;
            var state = receiverHost.State;
            return new LocalWebStatusSnapshot(
                Running: state == ReceiverHostState.Running,
                Faulted: state == ReceiverHostState.Faulted,
                FaultCategory: state == ReceiverHostState.Faulted ? "receiver_fault" : null,
                ReceiverName: options.ReceiverName,
                SenderConnected: remoteControl.HasSession,
                NowPlaying: new LocalWebNowPlayingSnapshot(
                    nowPlaying.Title,
                    nowPlaying.Artist,
                    nowPlaying.Album,
                    nowPlaying.Progress?.Duration.TotalSeconds,
                    nowPlaying.Progress?.Position.TotalSeconds,
                    nowPlaying.ArtworkByteCount > 0),
                Volume: new LocalWebVolumeSnapshot(nowPlaying.Volume?.Decibels, nowPlaying.Volume?.Muted),
                Upload: new LocalWebUploadSnapshot(options.FileUploadEnabled, options.MaxUploadBytes),
                PipelineMetrics: receiverHost.CapturePipelineMetrics());
        }

        public LocalWebArtworkSnapshot? GetArtworkSnapshot()
        {
            var nowPlaying = receiverHost.NowPlaying;
            return nowPlaying.ArtworkBytes is { Length: > 0 } bytes
                ? new LocalWebArtworkSnapshot(bytes, nowPlaying.ArtworkMimeType ?? "application/octet-stream")
                : null;
        }
    }

    private sealed class ReceiverRuntime : IAsyncDisposable
    {
        public ReceiverRuntime(
            IPAddress localAddress,
            WindowsStructuredLogger logger,
            IReadOnlyList<MdnsPublisher> mdnsPublishers,
            RtspServer rtspServer,
            HttpServer? httpServer,
            BcryptAppleChallengeResponder? appleChallengeResponder,
            BcryptRaopAesKeyDecryptor? aesKeyDecryptor,
            IPcmAudioSink? audioSink,
            ControllablePcmAudioSink? controllableAudioSink,
            DacpRemoteControlService dacpRemoteControl,
            PipelineMetricsRecorder pipelineMetrics)
        {
            LocalAddress = localAddress;
            Logger = logger;
            MdnsPublishers = mdnsPublishers;
            RtspServer = rtspServer;
            HttpServer = httpServer;
            AppleChallengeResponder = appleChallengeResponder;
            AesKeyDecryptor = aesKeyDecryptor;
            AudioSink = audioSink;
            ControllableAudioSink = controllableAudioSink;
            DacpRemoteControl = dacpRemoteControl;
            PipelineMetrics = pipelineMetrics;
            PipelineMetrics.Sample(DateTimeOffset.UtcNow);
            PipelineMetricsSampler = new System.Threading.Timer(
                static state => ((PipelineMetricsRecorder)state!).Sample(DateTimeOffset.UtcNow),
                PipelineMetrics,
                TimeSpan.FromSeconds(1),
                TimeSpan.FromSeconds(1));
        }

        public IPAddress LocalAddress { get; }

        public CancellationTokenSource Cancellation { get; } = new();

        public WindowsStructuredLogger Logger { get; }

        public IReadOnlyList<MdnsPublisher> MdnsPublishers { get; }

        public RtspServer RtspServer { get; }

        public HttpServer? HttpServer { get; }

        public BcryptAppleChallengeResponder? AppleChallengeResponder { get; }

        public BcryptRaopAesKeyDecryptor? AesKeyDecryptor { get; }

        public IPcmAudioSink? AudioSink { get; }

        public ControllablePcmAudioSink? ControllableAudioSink { get; }

        public DacpRemoteControlService DacpRemoteControl { get; }

        public PipelineMetricsRecorder PipelineMetrics { get; }

        private System.Threading.Timer PipelineMetricsSampler { get; }

        public async ValueTask DisposeAsync()
        {
            Cancellation.Cancel();
            PipelineMetricsSampler.Dispose();
            foreach (var publisher in MdnsPublishers)
            {
                await publisher.DisposeAsync().ConfigureAwait(false);
            }

            DacpRemoteControl.Dispose();
            AudioSink?.Dispose();
            AppleChallengeResponder?.Dispose();
            AesKeyDecryptor?.Dispose();
            Cancellation.Dispose();
            Logger.Dispose();
        }
    }
}
