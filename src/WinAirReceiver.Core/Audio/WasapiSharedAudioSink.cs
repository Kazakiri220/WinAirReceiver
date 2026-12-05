// SPDX-License-Identifier: GPL-3.0-or-later

using System.Buffers.Binary;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using WinAirReceiver.Alac;
using WinAirReceiver.Diagnostics;
using WinAirReceiver.Raop;

namespace WinAirReceiver.Audio;

[SupportedOSPlatform("windows")]
public sealed class WasapiSharedAudioSink : IPcmAudioSink
{
    private const long DefaultBufferDurationHns = 2_000_000;
    private const long StartupBufferDurationHns = 750_000;
    private const int MaxBufferWaitMilliseconds = 80;
    private const int BufferWaitSliceMilliseconds = 2;
    private const int MaxStartupDelayMilliseconds = 120;
    private const int DefaultDeviceCheckIntervalMilliseconds = 1_000;
    private const uint DeviceStateActive = 0x00000001;
    private const short WaveFormatPcm = 1;
    private const int WaveFormatExBytes = 18;

    private readonly object gate = new();
    private readonly IStructuredLogger logger;
    private readonly WasapiSharedAudioSinkOptions options;
    private IAudioClient? audioClient;
    private IAudioRenderClient? renderClient;
    private int sourceSampleRate;
    private int sourceChannels;
    private int sourceBitsPerSample;
    private int sourceBlockAlign;
    private uint bufferFrameCount;
    private string? activeOutputDeviceId;
    private bool usingFallbackDefaultDevice;
    private double playbackLinearGain = 1.0;
    private bool playbackMuted;
    private bool started;
    private bool disposed;
    private long firstBufferedTimestamp;
    private long nextDefaultDeviceCheckTimestamp;

    public WasapiSharedAudioSink(IStructuredLogger logger)
        : this(logger, new WasapiSharedAudioSinkOptions())
    {
    }

    public WasapiSharedAudioSink(IStructuredLogger logger, WasapiSharedAudioSinkOptions options)
    {
        this.logger = logger;
        this.options = options;
    }

    public string Name => options.FollowDefaultOutputDevice ? "wasapi-shared-default-render" : "wasapi-shared-render";

    public PcmAudioSinkWriteResult Write(AlacPcmBuffer pcm, RaopAudioFormat format)
    {
        lock (gate)
        {
            if (disposed)
            {
                return DropAll(pcm, "audio_sink_disposed");
            }

            if (!ValidatePcm(pcm, format, out var validationError))
            {
                return DropAll(pcm, validationError);
            }

            try
            {
                if (!EnsureInitialized(format, out var initializationError))
                {
                    return DropAll(pcm, initializationError);
                }

                var client = audioClient ?? throw new InvalidOperationException("WASAPI audio client is not initialized.");
                var renderer = renderClient ?? throw new InvalidOperationException("WASAPI render client is not initialized.");

                var waitStartedTimestamp = Stopwatch.GetTimestamp();
                var framesSubmitted = 0;
                var bytesSubmitted = 0;
                var lastAvailableFrames = 0;
                var lastPaddingFrames = 0;
                var sourceBytes = PreparePlaybackBytes(pcm);

                while (framesSubmitted < pcm.SampleCount)
                {
                    var framesRemaining = pcm.SampleCount - framesSubmitted;
                    var requestedFrames = Math.Min(framesRemaining, Math.Max(1, ClampToInt(bufferFrameCount)));
                    var waitTimedOut = false;
                    var availableFrames = WaitForAvailableFrames(
                        client,
                        requestedFrames,
                        waitStartedTimestamp,
                        out var paddingFrames,
                        ref waitTimedOut);

                    lastAvailableFrames = ClampToInt(availableFrames);
                    lastPaddingFrames = ClampToInt(paddingFrames);
                    if (availableFrames == 0)
                    {
                        break;
                    }

                    var framesToWrite = Math.Min(framesRemaining, ClampToInt(availableFrames));
                    if (framesToWrite <= 0)
                    {
                        break;
                    }

                    var byteOffset = checked(framesSubmitted * sourceBlockAlign);
                    var bytesToWrite = checked(framesToWrite * sourceBlockAlign);
                    Check(renderer.GetBuffer(checked((uint)framesToWrite), out var renderBuffer), "IAudioRenderClient.GetBuffer");

                    var releaseFlags = AudioClientBufferFlags.None;
                    try
                    {
                        Marshal.Copy(sourceBytes, byteOffset, renderBuffer, bytesToWrite);
                    }
                    catch
                    {
                        releaseFlags = AudioClientBufferFlags.Silent;
                        throw;
                    }
                    finally
                    {
                        Check(renderer.ReleaseBuffer(checked((uint)framesToWrite), releaseFlags), "IAudioRenderClient.ReleaseBuffer");
                    }

                    framesSubmitted += framesToWrite;
                    bytesSubmitted += bytesToWrite;

                    var bufferedFramesAfterWrite = Math.Min(bufferFrameCount, paddingFrames + checked((uint)framesToWrite));
                    StartIfReady(client, ClampToInt(bufferedFramesAfterWrite), format);

                    if (waitTimedOut)
                    {
                        break;
                    }
                }

                var droppedFrames = pcm.SampleCount - framesSubmitted;
                var droppedBytes = checked(droppedFrames * sourceBlockAlign);
                return new PcmAudioSinkWriteResult(
                    Accepted: framesSubmitted > 0,
                    FramesSubmitted: framesSubmitted,
                    BytesSubmitted: bytesSubmitted,
                    FramesDropped: droppedFrames,
                    BytesDropped: droppedBytes,
                    AvailableFrames: lastAvailableFrames,
                    PaddingFrames: lastPaddingFrames,
                    Error: droppedFrames == 0 ? null : GetBufferPressureError(framesSubmitted));
            }
            catch (Exception ex) when (ex is COMException or InvalidOperationException or ArgumentException or ArithmeticException)
            {
                ReleaseCore();
                logger.Log("warning", LogStages.Audio, "wasapi_shared_playback_write_failed", new Dictionary<string, object?>
                {
                    ["sink"] = Name,
                    ["message"] = ex.Message
                });
                return DropAll(pcm, ex.Message);
            }
        }
    }

    public void SetPlaybackVolume(double linearGain, bool muted)
    {
        lock (gate)
        {
            playbackLinearGain = double.IsFinite(linearGain) ? Math.Clamp(linearGain, 0.0, 1.0) : 1.0;
            playbackMuted = muted;
        }
    }

    public void Reset()
    {
        lock (gate)
        {
            if (!disposed)
            {
                ResetCore();
            }
        }
    }

    public void Dispose()
    {
        lock (gate)
        {
            if (disposed)
            {
                return;
            }

            disposed = true;
            ReleaseCore();
        }
    }

    private uint WaitForAvailableFrames(
        IAudioClient client,
        int requestedFrames,
        long waitStartedTimestamp,
        out uint paddingFrames,
        ref bool waitTimedOut)
    {
        while (true)
        {
            Check(client.GetCurrentPadding(out paddingFrames), "IAudioClient.GetCurrentPadding");
            var availableFrames = bufferFrameCount >= paddingFrames ? bufferFrameCount - paddingFrames : 0;
            if (availableFrames >= requestedFrames || !started || ElapsedMilliseconds(waitStartedTimestamp) >= MaxBufferWaitMilliseconds)
            {
                waitTimedOut = availableFrames < requestedFrames && started;
                return availableFrames;
            }

            Thread.Sleep(BufferWaitSliceMilliseconds);
        }
    }

    private void StartIfReady(IAudioClient client, int bufferedFrames, RaopAudioFormat format)
    {
        if (started || bufferedFrames <= 0)
        {
            return;
        }

        if (firstBufferedTimestamp == 0)
        {
            firstBufferedTimestamp = Stopwatch.GetTimestamp();
        }

        var startupBufferFrames = GetStartupBufferFrames(format);
        var nearlyFull = bufferFrameCount > 0
            && ClampToInt(bufferFrameCount) - bufferedFrames < Math.Max(1, format.SamplesPerFrame);
        var startupDelayElapsed = ElapsedMilliseconds(firstBufferedTimestamp) >= MaxStartupDelayMilliseconds;
        if (bufferedFrames < startupBufferFrames && !nearlyFull && !startupDelayElapsed)
        {
            return;
        }

        Check(client.Start(), "IAudioClient.Start");
        started = true;
        firstBufferedTimestamp = 0;

        logger.Log("information", LogStages.Audio, "wasapi_shared_playback_started", new Dictionary<string, object?>
        {
            ["sink"] = Name,
            ["bufferedFrames"] = bufferedFrames,
            ["startupBufferFrames"] = startupBufferFrames,
            ["bufferFrames"] = bufferFrameCount,
            ["startupDelayElapsed"] = startupDelayElapsed
        });
    }

    private int GetStartupBufferFrames(RaopAudioFormat format)
    {
        var bufferFrames = ClampToInt(bufferFrameCount);
        if (bufferFrames <= 0)
        {
            return Math.Max(1, format.SamplesPerFrame);
        }

        var durationFrames = FramesFromDuration(format.SampleRate, StartupBufferDurationHns);
        var packetFrames = Math.Max(1, format.SamplesPerFrame);
        var targetFrames = Math.Max(durationFrames, checked(packetFrames * 4));
        var minimumFrames = Math.Min(bufferFrames, packetFrames);
        var maximumFrames = Math.Max(minimumFrames, checked((int)((long)bufferFrames * 3 / 4)));
        return Math.Clamp(targetFrames, minimumFrames, maximumFrames);
    }

    private bool EnsureInitialized(RaopAudioFormat format, out string? error)
    {
        error = null;
        if (audioClient is not null
            && renderClient is not null
            && sourceSampleRate == format.SampleRate
            && sourceChannels == format.Channels
            && sourceBitsPerSample == format.SampleSize)
        {
            if (!ShouldReinitializeForDeviceChange())
            {
                return true;
            }
        }

        ReleaseCore();

        IMMDeviceEnumerator? enumerator = null;
        IMMDevice? device = null;
        IAudioClient? client = null;
        IAudioRenderClient? renderer = null;
        var formatPtr = IntPtr.Zero;

        try
        {
            enumerator = (IMMDeviceEnumerator)(object)new MMDeviceEnumerator();
            formatPtr = CreatePcmWaveFormat(format);

            string outputDeviceMode;
            string? outputDeviceId;
            bool fallbackActive;
            if (!TryAcquireInitializedClient(
                    enumerator,
                    formatPtr,
                    out device,
                    out client,
                    out renderer,
                    out bufferFrameCount,
                    out outputDeviceMode,
                    out outputDeviceId,
                    out fallbackActive,
                    out error))
            {
                return false;
            }

            sourceSampleRate = format.SampleRate;
            sourceChannels = format.Channels;
            sourceBitsPerSample = format.SampleSize;
            sourceBlockAlign = checked(format.Channels * (format.SampleSize / 8));
            activeOutputDeviceId = outputDeviceId;
            usingFallbackDefaultDevice = fallbackActive;
            nextDefaultDeviceCheckTimestamp = GetNextDefaultDeviceCheckTimestamp();
            audioClient = client;
            renderClient = renderer;
            client = null;
            renderer = null;

            if (fallbackActive)
            {
                logger.Log("information", LogStages.Audio, "wasapi_shared_selected_output_device_fallback_default", new Dictionary<string, object?>
                {
                    ["sink"] = Name,
                    ["selectedOutputDeviceId"] = options.OutputDeviceId,
                    ["fallbackOutputDeviceId"] = outputDeviceId
                });
            }

            logger.Log("information", LogStages.Audio, "wasapi_shared_playback_initialized", new Dictionary<string, object?>
            {
                ["sink"] = Name,
                ["sampleRate"] = sourceSampleRate,
                ["channels"] = sourceChannels,
                ["bitsPerSample"] = sourceBitsPerSample,
                ["blockAlign"] = sourceBlockAlign,
                ["bufferFrames"] = bufferFrameCount,
                ["bufferDurationMilliseconds"] = DefaultBufferDurationHns / 10_000,
                ["startupBufferFrames"] = GetStartupBufferFrames(format),
                ["startupBufferDurationMilliseconds"] = StartupBufferDurationHns / 10_000,
                ["maxBufferWaitMilliseconds"] = MaxBufferWaitMilliseconds,
                ["followDefaultOutputDevice"] = options.FollowDefaultOutputDevice,
                ["outputDeviceMode"] = outputDeviceMode,
                ["outputDeviceId"] = outputDeviceId
            });

            return true;
        }
        catch (Exception ex) when (ex is COMException or InvalidOperationException or ArgumentException or ArithmeticException)
        {
            error = ex.Message;
            return false;
        }
        finally
        {
            if (formatPtr != IntPtr.Zero)
            {
                Marshal.FreeCoTaskMem(formatPtr);
            }

            ReleaseComObject(renderer);
            ReleaseComObject(client);
            ReleaseComObject(device);
            ReleaseComObject(enumerator);
        }
    }

    private bool TryAcquireInitializedClient(
        IMMDeviceEnumerator enumerator,
        IntPtr formatPtr,
        out IMMDevice? device,
        out IAudioClient? client,
        out IAudioRenderClient? renderer,
        out uint initializedBufferFrames,
        out string outputDeviceMode,
        out string? outputDeviceId,
        out bool fallbackActive,
        out string? error)
    {
        device = null;
        client = null;
        renderer = null;
        initializedBufferFrames = 0;
        fallbackActive = false;

        if (!options.FollowDefaultOutputDevice && !string.IsNullOrWhiteSpace(options.OutputDeviceId))
        {
            IMMDevice? selectedDevice = null;
            try
            {
                if (enumerator.GetDevice(options.OutputDeviceId, out selectedDevice) >= 0
                    && selectedDevice is not null
                    && IsDeviceActive(selectedDevice)
                    && TryInitializeDeviceClient(
                        selectedDevice,
                        formatPtr,
                        out client,
                        out renderer,
                        out initializedBufferFrames,
                        out var selectedError))
                {
                    device = selectedDevice;
                    selectedDevice = null;
                    outputDeviceMode = "selected";
                    outputDeviceId = TryGetDeviceId(device) ?? options.OutputDeviceId;
                    error = null;
                    return true;
                }

                if (!options.FallbackToDefaultWhenSelectedUnavailable)
                {
                    outputDeviceMode = "selected";
                    outputDeviceId = options.OutputDeviceId;
                    error = $"Selected output device '{options.OutputDeviceId}' is currently unavailable.";
                    return false;
                }
            }
            finally
            {
                ReleaseComObject(selectedDevice);
            }

            Check(enumerator.GetDefaultAudioEndpoint(EDataFlow.Render, ERole.Multimedia, out device), "IMMDeviceEnumerator.GetDefaultAudioEndpoint");
            if (!TryInitializeDeviceClient(device, formatPtr, out client, out renderer, out initializedBufferFrames, out error))
            {
                outputDeviceMode = "selected-fallback-default";
                outputDeviceId = TryGetDeviceId(device);
                return false;
            }

            outputDeviceMode = "selected-fallback-default";
            outputDeviceId = TryGetDeviceId(device);
            fallbackActive = true;
            return true;
        }

        Check(enumerator.GetDefaultAudioEndpoint(EDataFlow.Render, ERole.Multimedia, out device), "IMMDeviceEnumerator.GetDefaultAudioEndpoint");
        if (!TryInitializeDeviceClient(device, formatPtr, out client, out renderer, out initializedBufferFrames, out error))
        {
            outputDeviceMode = "default";
            outputDeviceId = TryGetDeviceId(device);
            return false;
        }

        outputDeviceMode = "default";
        outputDeviceId = TryGetDeviceId(device);
        return true;
    }

    private static bool TryInitializeDeviceClient(
        IMMDevice device,
        IntPtr formatPtr,
        out IAudioClient? client,
        out IAudioRenderClient? renderer,
        out uint bufferFrames,
        out string? error)
    {
        client = null;
        renderer = null;
        bufferFrames = 0;
        error = null;

        try
        {
            var audioClientId = typeof(IAudioClient).GUID;
            Check(device.Activate(ref audioClientId, ClsCtx.All, IntPtr.Zero, out var audioClientObject), "IMMDevice.Activate(IAudioClient)");
            client = (IAudioClient)audioClientObject;

            var sessionGuid = Guid.Empty;
            var streamFlags = AudioClientStreamFlags.AutoConvertPcm | AudioClientStreamFlags.SrcDefaultQuality;
            var initializeHr = client.Initialize(
                AudioClientShareMode.Shared,
                streamFlags,
                DefaultBufferDurationHns,
                0,
                formatPtr,
                ref sessionGuid);
            if (initializeHr < 0)
            {
                error = FormatHResult(initializeHr, "IAudioClient.Initialize(shared PCM)");
                ReleaseComObject(client);
                client = null;
                return false;
            }

            Check(client.GetBufferSize(out bufferFrames), "IAudioClient.GetBufferSize");
            var renderClientId = typeof(IAudioRenderClient).GUID;
            Check(client.GetService(ref renderClientId, out var renderClientPointer), "IAudioClient.GetService(IAudioRenderClient)");
            try
            {
                renderer = (IAudioRenderClient)Marshal.GetObjectForIUnknown(renderClientPointer);
            }
            finally
            {
                Marshal.Release(renderClientPointer);
            }

            return true;
        }
        catch (Exception ex) when (ex is COMException or InvalidOperationException)
        {
            error = ex.Message;
            ReleaseComObject(renderer);
            ReleaseComObject(client);
            renderer = null;
            client = null;
            bufferFrames = 0;
            return false;
        }
    }

    private bool ShouldReinitializeForDeviceChange()
    {
        var followDefault = options.FollowDefaultOutputDevice || string.IsNullOrWhiteSpace(options.OutputDeviceId);
        if (!followDefault && !usingFallbackDefaultDevice)
        {
            return false;
        }

        if (string.IsNullOrWhiteSpace(activeOutputDeviceId))
        {
            return false;
        }

        var now = Stopwatch.GetTimestamp();
        if (now < nextDefaultDeviceCheckTimestamp)
        {
            return false;
        }

        nextDefaultDeviceCheckTimestamp = GetNextDefaultDeviceCheckTimestamp();

        try
        {
            if (usingFallbackDefaultDevice && !string.IsNullOrWhiteSpace(options.OutputDeviceId))
            {
                if (IsRenderDeviceActive(options.OutputDeviceId))
                {
                    logger.Log("information", LogStages.Audio, "wasapi_shared_selected_output_device_reconnected", new Dictionary<string, object?>
                    {
                        ["sink"] = Name,
                        ["selectedOutputDeviceId"] = options.OutputDeviceId,
                        ["previousFallbackOutputDeviceId"] = activeOutputDeviceId
                    });
                    return true;
                }
            }

            var defaultOutputDeviceId = GetDefaultRenderDeviceId();
            if (string.IsNullOrWhiteSpace(defaultOutputDeviceId)
                || string.Equals(defaultOutputDeviceId, activeOutputDeviceId, StringComparison.Ordinal))
            {
                return false;
            }

            logger.Log("information", LogStages.Audio, "wasapi_shared_default_output_device_changed", new Dictionary<string, object?>
            {
                ["sink"] = Name,
                ["previousOutputDeviceId"] = activeOutputDeviceId,
                ["currentOutputDeviceId"] = defaultOutputDeviceId
            });
            return true;
        }
        catch (Exception ex) when (ex is COMException or InvalidOperationException)
        {
            logger.Log("warning", LogStages.Audio, "wasapi_shared_default_output_device_check_failed", new Dictionary<string, object?>
            {
                ["sink"] = Name,
                ["message"] = ex.Message
            });
            return false;
        }
    }

    private static bool IsRenderDeviceActive(string deviceId)
    {
        IMMDeviceEnumerator? enumerator = null;
        IMMDevice? device = null;

        try
        {
            enumerator = (IMMDeviceEnumerator)(object)new MMDeviceEnumerator();
            if (enumerator.GetDevice(deviceId, out device) < 0 || device is null)
            {
                return false;
            }

            return IsDeviceActive(device);
        }
        catch (Exception ex) when (ex is COMException or InvalidOperationException or InvalidCastException)
        {
            return false;
        }
        finally
        {
            ReleaseComObject(device);
            ReleaseComObject(enumerator);
        }
    }

    private static bool IsDeviceActive(IMMDevice device)
    {
        return device.GetState(out var state) >= 0 && (state & DeviceStateActive) == DeviceStateActive;
    }

    private static string? GetDefaultRenderDeviceId()
    {
        IMMDeviceEnumerator? enumerator = null;
        IMMDevice? device = null;

        try
        {
            enumerator = (IMMDeviceEnumerator)(object)new MMDeviceEnumerator();
            Check(enumerator.GetDefaultAudioEndpoint(EDataFlow.Render, ERole.Multimedia, out device), "IMMDeviceEnumerator.GetDefaultAudioEndpoint");
            return TryGetDeviceId(device);
        }
        finally
        {
            ReleaseComObject(device);
            ReleaseComObject(enumerator);
        }
    }

    private static string? TryGetDeviceId(IMMDevice device)
    {
        try
        {
            Check(device.GetId(out var id), "IMMDevice.GetId");
            return id;
        }
        catch (Exception ex) when (ex is COMException or InvalidOperationException)
        {
            return null;
        }
    }

    private void ResetCore()
    {
        if (audioClient is null)
        {
            started = false;
            firstBufferedTimestamp = 0;
            return;
        }

        try
        {
            if (started)
            {
                Check(audioClient.Stop(), "IAudioClient.Stop");
            }

            Check(audioClient.Reset(), "IAudioClient.Reset");
        }
        catch (Exception ex) when (ex is COMException or InvalidOperationException)
        {
            logger.Log("warning", LogStages.Audio, "wasapi_shared_playback_reset_failed", new Dictionary<string, object?>
            {
                ["sink"] = Name,
                ["message"] = ex.Message
            });
            ReleaseCore();
        }
        finally
        {
            started = false;
            firstBufferedTimestamp = 0;
        }
    }

    private void ReleaseCore()
    {
        if (audioClient is not null)
        {
            try
            {
                if (started)
                {
                    _ = audioClient.Stop();
                }
            }
            catch (COMException)
            {
            }
        }

        started = false;
        firstBufferedTimestamp = 0;
        ReleaseComObject(renderClient);
        ReleaseComObject(audioClient);
        renderClient = null;
        audioClient = null;
        bufferFrameCount = 0;
        activeOutputDeviceId = null;
        usingFallbackDefaultDevice = false;
        sourceSampleRate = 0;
        sourceChannels = 0;
        sourceBitsPerSample = 0;
        sourceBlockAlign = 0;
        nextDefaultDeviceCheckTimestamp = 0;
    }

    private static bool ValidatePcm(AlacPcmBuffer pcm, RaopAudioFormat format, out string? error)
    {
        error = null;
        if (!pcm.IsInterleaved || !pcm.IsLittleEndian)
        {
            error = "pcm_buffer_layout_not_supported";
            return false;
        }

        if (format.SampleSize != 16 || pcm.BitsPerSample != 16 || pcm.BytesPerSample != 2)
        {
            error = "pcm_sample_size_not_supported";
            return false;
        }

        if (format.SampleRate <= 0 || format.Channels <= 0)
        {
            error = "raop_audio_format_invalid";
            return false;
        }

        if (pcm.ChannelCount != format.Channels)
        {
            error = "pcm_channel_count_mismatch";
            return false;
        }

        var expectedBytes = checked(pcm.SampleCount * pcm.ChannelCount * pcm.BytesPerSample);
        if (pcm.InterleavedLittleEndianBytes.Length < expectedBytes)
        {
            error = "pcm_buffer_too_short";
            return false;
        }

        return true;
    }

    private byte[] PreparePlaybackBytes(AlacPcmBuffer pcm)
    {
        if (!playbackMuted && Math.Abs(playbackLinearGain - 1.0) < 0.000001)
        {
            return pcm.InterleavedLittleEndianBytes;
        }

        var byteCount = checked(pcm.SampleCount * pcm.ChannelCount * pcm.BytesPerSample);
        var adjusted = new byte[byteCount];
        if (playbackMuted || playbackLinearGain <= 0)
        {
            return adjusted;
        }

        for (var offset = 0; offset < byteCount; offset += 2)
        {
            var sample = BinaryPrimitives.ReadInt16LittleEndian(pcm.InterleavedLittleEndianBytes.AsSpan(offset, 2));
            var scaled = (int)Math.Round(sample * playbackLinearGain, MidpointRounding.AwayFromZero);
            var clamped = Math.Clamp(scaled, short.MinValue, short.MaxValue);
            BinaryPrimitives.WriteInt16LittleEndian(adjusted.AsSpan(offset, 2), checked((short)clamped));
        }

        return adjusted;
    }

    private static IntPtr CreatePcmWaveFormat(RaopAudioFormat format)
    {
        var bytesPerSample = checked(format.SampleSize / 8);
        var blockAlign = checked((short)(format.Channels * bytesPerSample));
        var averageBytesPerSecond = checked(format.SampleRate * blockAlign);
        var formatPtr = Marshal.AllocCoTaskMem(WaveFormatExBytes);
        Marshal.WriteInt16(formatPtr, 0, WaveFormatPcm);
        Marshal.WriteInt16(formatPtr, 2, checked((short)format.Channels));
        Marshal.WriteInt32(formatPtr, 4, format.SampleRate);
        Marshal.WriteInt32(formatPtr, 8, averageBytesPerSecond);
        Marshal.WriteInt16(formatPtr, 12, blockAlign);
        Marshal.WriteInt16(formatPtr, 14, checked((short)format.SampleSize));
        Marshal.WriteInt16(formatPtr, 16, 0);
        return formatPtr;
    }

    private static PcmAudioSinkWriteResult DropAll(AlacPcmBuffer pcm, string? error)
    {
        return new PcmAudioSinkWriteResult(
            Accepted: false,
            FramesSubmitted: 0,
            BytesSubmitted: 0,
            FramesDropped: pcm.SampleCount,
            BytesDropped: pcm.InterleavedLittleEndianBytes.Length,
            AvailableFrames: null,
            PaddingFrames: null,
            Error: error);
    }

    private static string GetBufferPressureError(int framesSubmitted)
    {
        return framesSubmitted == 0 ? "wasapi_shared_buffer_full" : "wasapi_shared_buffer_partially_full";
    }

    private static int FramesFromDuration(int sampleRate, long durationHns)
    {
        var frames = ((long)sampleRate * durationHns + 9_999_999) / 10_000_000;
        return frames > int.MaxValue ? int.MaxValue : Math.Max(1, (int)frames);
    }

    private static long ElapsedMilliseconds(long startedTimestamp)
    {
        if (startedTimestamp <= 0)
        {
            return 0;
        }

        var elapsedTicks = Stopwatch.GetTimestamp() - startedTimestamp;
        return (long)(elapsedTicks * 1000d / Stopwatch.Frequency);
    }

    private static long GetNextDefaultDeviceCheckTimestamp()
    {
        return Stopwatch.GetTimestamp() + (long)(DefaultDeviceCheckIntervalMilliseconds / 1000d * Stopwatch.Frequency);
    }

    private static int ClampToInt(uint value)
    {
        return value > int.MaxValue ? int.MaxValue : (int)value;
    }

    private static void Check(int hr, string operation)
    {
        if (hr < 0)
        {
            throw new InvalidOperationException(FormatHResult(hr, operation), Marshal.GetExceptionForHR(hr));
        }
    }

    private static string FormatHResult(int hr, string operation)
    {
        return string.Create(
            System.Globalization.CultureInfo.InvariantCulture,
            $"{operation} failed with HRESULT 0x{unchecked((uint)hr):X8}.");
    }

    private static void ReleaseComObject(object? comObject)
    {
        if (comObject is not null && Marshal.IsComObject(comObject))
        {
            _ = Marshal.FinalReleaseComObject(comObject);
        }
    }

    [ComImport]
    [Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")]
    private sealed class MMDeviceEnumerator
    {
    }

    [ComImport]
    [Guid("A95664D2-9614-4F35-A746-DE8DB63617E6")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMMDeviceEnumerator
    {
        [PreserveSig]
        int EnumAudioEndpoints(EDataFlow dataFlow, uint stateMask, out IntPtr devices);

        [PreserveSig]
        int GetDefaultAudioEndpoint(EDataFlow dataFlow, ERole role, out IMMDevice endpoint);

        [PreserveSig]
        int GetDevice([MarshalAs(UnmanagedType.LPWStr)] string id, out IMMDevice endpoint);

        [PreserveSig]
        int RegisterEndpointNotificationCallback(IntPtr client);

        [PreserveSig]
        int UnregisterEndpointNotificationCallback(IntPtr client);
    }

    [ComImport]
    [Guid("D666063F-1587-4E43-81F1-B948E807363F")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMMDevice
    {
        [PreserveSig]
        int Activate(ref Guid iid, ClsCtx clsCtx, IntPtr activationParams, [MarshalAs(UnmanagedType.IUnknown)] out object instance);

        [PreserveSig]
        int OpenPropertyStore(int accessMode, out IntPtr properties);

        [PreserveSig]
        int GetId([MarshalAs(UnmanagedType.LPWStr)] out string id);

        [PreserveSig]
        int GetState(out uint state);
    }

    [ComImport]
    [Guid("1CB9AD4C-DBFA-4C32-B178-C2F568A703B2")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAudioClient
    {
        [PreserveSig]
        int Initialize(AudioClientShareMode shareMode, AudioClientStreamFlags streamFlags, long bufferDuration, long periodicity, IntPtr format, ref Guid audioSessionGuid);

        [PreserveSig]
        int GetBufferSize(out uint bufferFrameCount);

        [PreserveSig]
        int GetStreamLatency(out long latency);

        [PreserveSig]
        int GetCurrentPadding(out uint paddingFrames);

        [PreserveSig]
        int IsFormatSupported(AudioClientShareMode shareMode, IntPtr format, out IntPtr closestMatch);

        [PreserveSig]
        int GetMixFormat(out IntPtr deviceFormat);

        [PreserveSig]
        int GetDevicePeriod(out long defaultDevicePeriod, out long minimumDevicePeriod);

        [PreserveSig]
        int Start();

        [PreserveSig]
        int Stop();

        [PreserveSig]
        int Reset();

        [PreserveSig]
        int SetEventHandle(IntPtr eventHandle);

        [PreserveSig]
        int GetService(ref Guid serviceId, out IntPtr service);
    }

    [ComImport]
    [Guid("F294ACFC-3146-4483-A7BF-ADDCA7C260E2")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAudioRenderClient
    {
        [PreserveSig]
        int GetBuffer(uint framesRequested, out IntPtr data);

        [PreserveSig]
        int ReleaseBuffer(uint framesWritten, AudioClientBufferFlags flags);
    }

    private enum EDataFlow
    {
        Render = 0,
        Capture = 1,
        All = 2
    }

    private enum ERole
    {
        Console = 0,
        Multimedia = 1,
        Communications = 2
    }

    private enum AudioClientShareMode
    {
        Shared = 0,
        Exclusive = 1
    }

    [Flags]
    private enum AudioClientStreamFlags
    {
        None = 0,
        SrcDefaultQuality = 0x08000000,
        AutoConvertPcm = unchecked((int)0x80000000)
    }

    [Flags]
    private enum AudioClientBufferFlags
    {
        None = 0,
        Silent = 0x2
    }

    [Flags]
    private enum ClsCtx
    {
        InprocServer = 0x1,
        InprocHandler = 0x2,
        LocalServer = 0x4,
        RemoteServer = 0x10,
        All = InprocServer | InprocHandler | LocalServer | RemoteServer
    }
}
