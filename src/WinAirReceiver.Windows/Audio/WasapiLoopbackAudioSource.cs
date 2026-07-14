// SPDX-License-Identifier: GPL-3.0-or-later

using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Threading.Channels;
using WinAirReceiver.Audio;
using WinAirReceiver.Diagnostics;

namespace WinAirReceiver.Windows.Audio;

[SupportedOSPlatform("windows")]
internal sealed class WasapiLoopbackAudioSource : IPcmAudioSource
{
    private const long BufferDurationHns = 200_000;
    private const uint CoinitMultithreaded = 0;
    private const int CapturePollMilliseconds = 4;
    private readonly object gate = new();
    private readonly IStructuredLogger logger;
    private readonly Channel<PcmAudioFrame> frames = Channel.CreateBounded<PcmAudioFrame>(new BoundedChannelOptions(64)
    {
        FullMode = BoundedChannelFullMode.Wait,
        SingleReader = true,
        SingleWriter = true
    });
    private readonly CancellationTokenSource cancellation = new();
    private Thread? captureThread;
    private PcmAudioFormat? currentFormat;
    private int started;
    private int disposed;

    public WasapiLoopbackAudioSource(IStructuredLogger logger)
    {
        this.logger = logger ?? throw new ArgumentNullException(nameof(logger));
    }

    public string Name => "wasapi-loopback-default-render";

    public PcmAudioFormat? CurrentFormat
    {
        get
        {
            lock (gate)
            {
                return currentFormat;
            }
        }
    }

    public async IAsyncEnumerable<PcmAudioFrame> ReadFramesAsync([EnumeratorCancellation] CancellationToken cancellationToken)
    {
        StartCaptureIfNeeded();
        using var linkedCancellation = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, cancellation.Token);
        await foreach (var frame in frames.Reader.ReadAllAsync(linkedCancellation.Token).ConfigureAwait(false))
        {
            yield return frame;
        }
    }

    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref disposed, 1) != 0)
        {
            return;
        }

        cancellation.Cancel();
        Thread? thread;
        lock (gate)
        {
            thread = captureThread;
        }

        if (thread is { IsAlive: true })
        {
            await Task.Run(() => thread.Join(TimeSpan.FromSeconds(2))).ConfigureAwait(false);
        }

        frames.Writer.TryComplete();
        cancellation.Dispose();
    }

    private void StartCaptureIfNeeded()
    {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref disposed) != 0, this);
        if (Interlocked.CompareExchange(ref started, 1, 0) != 0)
        {
            return;
        }

        var thread = new Thread(CaptureLoop)
        {
            IsBackground = true,
            Name = "WinAirReceiver WASAPI loopback capture"
        };
        thread.SetApartmentState(ApartmentState.MTA);
        lock (gate)
        {
            captureThread = thread;
        }

        thread.Start();
    }

    private void CaptureLoop()
    {
        var coInitializeResult = CoInitializeEx(IntPtr.Zero, CoinitMultithreaded);
        var shouldUninitialize = coInitializeResult >= 0;
        Exception? completionError = null;
        try
        {
            Check(coInitializeResult, "CoInitializeEx");
            RunCaptureLoop();
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
        {
        }
        catch (Exception ex)
        {
            completionError = ex;
            logger.Log("warning", LogStages.Sender, "wasapi_loopback_capture_stopped", new Dictionary<string, object?>
            {
                ["source"] = Name,
                ["exceptionType"] = ex.GetType().Name,
                ["message"] = ex.Message
            });
        }
        finally
        {
            frames.Writer.TryComplete(completionError);
            if (shouldUninitialize)
            {
                CoUninitialize();
            }
        }
    }

    private void RunCaptureLoop()
    {
        IMMDeviceEnumerator? enumerator = null;
        IMMDevice? device = null;
        IAudioClient? audioClient = null;
        IAudioCaptureClient? captureClient = null;
        var mixFormatPointer = IntPtr.Zero;
        var startedClient = false;

        try
        {
            enumerator = (IMMDeviceEnumerator)(object)new MMDeviceEnumerator();
            Check(enumerator.GetDefaultAudioEndpoint(EDataFlow.Render, ERole.Multimedia, out device), "IMMDeviceEnumerator.GetDefaultAudioEndpoint(render)");

            var audioClientId = typeof(IAudioClient).GUID;
            Check(device.Activate(ref audioClientId, ClsCtx.All, IntPtr.Zero, out var audioClientObject), "IMMDevice.Activate(IAudioClient)");
            audioClient = (IAudioClient)audioClientObject;

            Check(audioClient.GetMixFormat(out mixFormatPointer), "IAudioClient.GetMixFormat");
            var format = ParseMixFormat(mixFormatPointer);
            var sessionGuid = Guid.Empty;
            Check(audioClient.Initialize(
                AudioClientShareMode.Shared,
                AudioClientStreamFlags.Loopback,
                BufferDurationHns,
                0,
                mixFormatPointer,
                ref sessionGuid), "IAudioClient.Initialize(loopback)");
            Check(audioClient.GetBufferSize(out var bufferFrames), "IAudioClient.GetBufferSize");

            var captureClientId = typeof(IAudioCaptureClient).GUID;
            Check(audioClient.GetService(ref captureClientId, out var captureClientPointer), "IAudioClient.GetService(IAudioCaptureClient)");
            try
            {
                captureClient = (IAudioCaptureClient)Marshal.GetObjectForIUnknown(captureClientPointer);
            }
            finally
            {
                Marshal.Release(captureClientPointer);
            }

            lock (gate)
            {
                currentFormat = format;
            }

            Check(audioClient.Start(), "IAudioClient.Start(loopback)");
            startedClient = true;
            logger.Log("information", LogStages.Sender, "wasapi_loopback_capture_started", new Dictionary<string, object?>
            {
                ["source"] = Name,
                ["sampleRate"] = format.SampleRate,
                ["channels"] = format.Channels,
                ["sampleFormat"] = format.SampleFormat.ToString(),
                ["blockAlign"] = format.BlockAlign,
                ["bufferFrames"] = bufferFrames
            });

            var gapFiller = new PcmFrameGapFiller(format);
            while (!cancellation.IsCancellationRequested)
            {
                Check(captureClient.GetNextPacketSize(out var nextPacketFrames), "IAudioCaptureClient.GetNextPacketSize");
                if (nextPacketFrames == 0)
                {
                    Thread.Sleep(CapturePollMilliseconds);
                    continue;
                }

                ReadPacket(captureClient, format, bufferFrames, gapFiller);
            }
        }
        finally
        {
            if (audioClient is not null && startedClient)
            {
                TryStopAndReset(audioClient);
            }

            if (mixFormatPointer != IntPtr.Zero)
            {
                Marshal.FreeCoTaskMem(mixFormatPointer);
            }

            ReleaseComObject(captureClient);
            ReleaseComObject(audioClient);
            ReleaseComObject(device);
            ReleaseComObject(enumerator);
        }
    }

    private void ReadPacket(
        IAudioCaptureClient captureClient,
        PcmAudioFormat format,
        uint bufferFrames,
        PcmFrameGapFiller gapFiller)
    {
        Check(captureClient.GetBuffer(out var data, out var frameCount, out var flags, out var devicePosition, out _), "IAudioCaptureClient.GetBuffer");
        try
        {
            if (frameCount == 0)
            {
                return;
            }

            if (frameCount > bufferFrames || frameCount > int.MaxValue)
            {
                throw new InvalidOperationException("WASAPI loopback capture returned an invalid frame count.");
            }

            var framesToCopy = checked((int)frameCount);
            var byteCount = checked(framesToCopy * format.BlockAlign);
            var bytes = new byte[byteCount];
            var silent = (flags & AudioClientBufferFlags.Silent) != 0;
            if (!silent)
            {
                if (data == IntPtr.Zero)
                {
                    throw new InvalidOperationException("WASAPI loopback capture returned no data for a non-silent buffer.");
                }

                Marshal.Copy(data, bytes, 0, byteCount);
            }

            var frame = new PcmAudioFrame(format, bytes, framesToCopy, checked((long)devicePosition), silent);
            foreach (var continuousFrame in gapFiller.Fill(frame))
            {
                frames.Writer.WriteAsync(continuousFrame, cancellation.Token).AsTask().GetAwaiter().GetResult();
            }
        }
        finally
        {
            Check(captureClient.ReleaseBuffer(frameCount), "IAudioCaptureClient.ReleaseBuffer");
        }
    }

    private static PcmAudioFormat ParseMixFormat(IntPtr formatPointer)
    {
        const short WaveFormatPcm = 1;
        const short WaveFormatIeeeFloat = 3;
        const short WaveFormatExtensible = unchecked((short)0xfffe);
        const int WaveFormatExtensibleSubFormatOffset = 24;
        var formatTag = Marshal.ReadInt16(formatPointer, 0);
        var channels = Marshal.ReadInt16(formatPointer, 2);
        var sampleRate = Marshal.ReadInt32(formatPointer, 4);
        var blockAlign = Marshal.ReadInt16(formatPointer, 12);
        var bitsPerSample = Marshal.ReadInt16(formatPointer, 14);
        if (formatTag == WaveFormatExtensible)
        {
            formatTag = Marshal.PtrToStructure<Guid>(IntPtr.Add(formatPointer, WaveFormatExtensibleSubFormatOffset)) switch
            {
                var subFormat when subFormat == new Guid("00000001-0000-0010-8000-00aa00389b71") => WaveFormatPcm,
                var subFormat when subFormat == new Guid("00000003-0000-0010-8000-00aa00389b71") => WaveFormatIeeeFloat,
                _ => throw new InvalidOperationException("The default render mix format is not PCM or IEEE float.")
            };
        }

        var sampleFormat = formatTag switch
        {
            WaveFormatPcm when bitsPerSample == 16 => PcmSampleFormat.SignedInt16,
            WaveFormatIeeeFloat when bitsPerSample == 32 => PcmSampleFormat.IeeeFloat32,
            _ => throw new InvalidOperationException("The default render mix format must be 16-bit PCM or 32-bit IEEE float.")
        };
        var format = new PcmAudioFormat(sampleRate, channels, sampleFormat);
        if (blockAlign != format.BlockAlign)
        {
            throw new InvalidOperationException("The default render mix format has an unsupported block alignment.");
        }

        return format;
    }

    private static void TryStopAndReset(IAudioClient audioClient)
    {
        try
        {
            Check(audioClient.Stop(), "IAudioClient.Stop(loopback)");
            Check(audioClient.Reset(), "IAudioClient.Reset(loopback)");
        }
        catch (Exception ex) when (ex is COMException or InvalidOperationException)
        {
        }
    }

    private static void Check(int hr, string operation)
    {
        if (hr < 0)
        {
            throw new InvalidOperationException(
                string.Create(System.Globalization.CultureInfo.InvariantCulture, $"{operation} failed with HRESULT 0x{unchecked((uint)hr):X8}."),
                Marshal.GetExceptionForHR(hr));
        }
    }

    private static void ReleaseComObject(object? comObject)
    {
        if (comObject is not null && Marshal.IsComObject(comObject))
        {
            _ = Marshal.FinalReleaseComObject(comObject);
        }
    }

    [DllImport("ole32.dll")]
    private static extern int CoInitializeEx(IntPtr reserved, uint coInit);

    [DllImport("ole32.dll")]
    private static extern void CoUninitialize();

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
    [Guid("C8ADBD64-E71E-48A0-A4DE-185C395CD317")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAudioCaptureClient
    {
        [PreserveSig]
        int GetBuffer(out IntPtr data, out uint framesToRead, out AudioClientBufferFlags flags, out ulong devicePosition, out ulong qpcPosition);

        [PreserveSig]
        int ReleaseBuffer(uint framesRead);

        [PreserveSig]
        int GetNextPacketSize(out uint packetFrames);
    }

    private enum EDataFlow
    {
        Render = 0
    }

    private enum ERole
    {
        Multimedia = 1
    }

    private enum AudioClientShareMode
    {
        Shared = 0
    }

    [Flags]
    private enum AudioClientStreamFlags
    {
        Loopback = 0x00020000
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
