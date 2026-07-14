// SPDX-License-Identifier: GPL-3.0-or-later

using System.Buffers.Binary;
using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using WinAirReceiver.Diagnostics;
using WinAirReceiver.Raop;
using WinAirReceiver.Sdp;

namespace WinAirReceiver.Sender;

public sealed record RaopSenderTarget
{
    public RaopSenderTarget(IPAddress address, int rtspPort)
    {
        Address = address ?? throw new ArgumentNullException(nameof(address));
        if (rtspPort is < 1 or > 65_535)
        {
            throw new ArgumentOutOfRangeException(nameof(rtspPort), "RTSP port must be between 1 and 65535.");
        }

        RtspPort = rtspPort;
    }

    public IPAddress Address { get; }

    public int RtspPort { get; }
}

public sealed record RaopSenderClientOptions(
    bool EncryptAudio = false,
    bool SendAppleChallenge = false);

public sealed class RaopSenderClient : IAsyncDisposable
{
    private static readonly TimeSpan GracefulTeardownTimeout = TimeSpan.FromSeconds(2);
    private readonly RaopSenderTarget target;
    private readonly IStructuredLogger logger;
    private readonly IRaopSenderClock senderClock;
    private readonly RaopSenderClientOptions options;
    private readonly SemaphoreSlim commandGate = new(1, 1);
    private TcpClient? tcpClient;
    private RaopRtspConnection? rtspConnection;
    private UdpClient? dataClient;
    private UdpClient? controlClient;
    private UdpClient? timingClient;
    private RaopTimingChannel? timingChannel;
    private string? rtspSessionId;
    private long sentFrames;
    private long? pacingStartTimestamp;
    private int disposed;

    public RaopSenderClient(
        RaopSenderTarget target,
        IStructuredLogger logger,
        IRaopSenderClock? senderClock = null,
        RaopSenderClientOptions? options = null)
    {
        this.target = target ?? throw new ArgumentNullException(nameof(target));
        this.logger = logger ?? throw new ArgumentNullException(nameof(logger));
        this.senderClock = senderClock ?? new StopwatchRaopSenderClock();
        this.options = options ?? new RaopSenderClientOptions();
    }

    public RaopSenderSession? Session { get; private set; }

    public async Task ConnectAsync(CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref disposed) != 0, this);
        await commandGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (rtspConnection is not null)
            {
                throw new InvalidOperationException("RAOP sender is already connected.");
            }

            await ConnectCoreAsync(cancellationToken).ConfigureAwait(false);
        }
        catch
        {
            await ReleaseResourcesAsync().ConfigureAwait(false);
            throw;
        }
        finally
        {
            commandGate.Release();
        }
    }

    public async Task SendPcmAsync(ReadOnlyMemory<byte> interleavedPcm, CancellationToken cancellationToken = default)
    {
        var session = Session ?? throw new InvalidOperationException("RAOP sender is not connected.");
        var udp = dataClient ?? throw new InvalidOperationException("RAOP sender data channel is unavailable.");
        var bytesPerFrame = checked(session.Format.Channels * (session.Format.SampleSize / 8));
        if (interleavedPcm.Length == 0 || interleavedPcm.Length % bytesPerFrame != 0)
        {
            throw new ArgumentException("PCM byte length must contain complete negotiated audio frames.", nameof(interleavedPcm));
        }

        var dataEndpoint = new IPEndPoint(target.Address, session.DataPort);
        var totalFrames = interleavedPcm.Length / bytesPerFrame;
        var frameOffset = 0;
        while (frameOffset < totalFrames)
        {
            var packetFrames = Math.Min(session.Format.SamplesPerFrame, totalFrames - frameOffset);
            await PaceBeforePacketAsync(session, cancellationToken).ConfigureAwait(false);
            var byteOffset = checked(frameOffset * bytesPerFrame);
            var byteCount = checked(packetFrames * bytesPerFrame);
            var packet = session.CreatePacket(interleavedPcm.Span.Slice(byteOffset, byteCount), packetFrames);
            await udp.SendAsync(packet.Bytes, dataEndpoint, cancellationToken).ConfigureAwait(false);
            sentFrames = checked(sentFrames + packetFrames);
            frameOffset += packetFrames;
        }
    }

    public Task SetVolumeAsync(double decibels, CancellationToken cancellationToken = default)
    {
        if (!double.IsFinite(decibels))
        {
            throw new ArgumentOutOfRangeException(nameof(decibels));
        }

        var body = string.Create(CultureInfo.InvariantCulture, $"volume: {Math.Clamp(decibels, -144.0, 0.0):0.###}\r\n");
        return SendControlRequestAsync("SET_PARAMETER", new Dictionary<string, string>
        {
            ["Content-Type"] = "text/parameters"
        }, body, cancellationToken);
    }

    public Task FlushAsync(CancellationToken cancellationToken = default)
    {
        pacingStartTimestamp = null;
        sentFrames = 0;
        return SendControlRequestAsync("FLUSH", null, string.Empty, cancellationToken);
    }

    public async Task StopAsync(CancellationToken cancellationToken = default)
    {
        // Shutdown must eventually release sockets even when a target stops answering RTSP.
        await commandGate.WaitAsync().ConfigureAwait(false);
        try
        {
            if (rtspConnection is not null)
            {
                try
                {
                    await SendRtspAsync("TEARDOWN", null, string.Empty, cancellationToken).ConfigureAwait(false);
                }
                catch (Exception ex) when (ex is IOException or SocketException or InvalidOperationException or ObjectDisposedException)
                {
                    logger.Log("warning", LogStages.Sender, "raop_sender_teardown_failed", new Dictionary<string, object?>
                    {
                        ["message"] = ex.Message
                    }, remoteIp: target.Address.ToString());
                }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                {
                    // The caller bounded the best-effort TEARDOWN; resource release still follows.
                }
            }
        }
        finally
        {
            try
            {
                await ReleaseResourcesAsync().ConfigureAwait(false);
            }
            finally
            {
                commandGate.Release();
            }
        }
    }

    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref disposed, 1) != 0)
        {
            return;
        }

        using var teardownCancellation = new CancellationTokenSource(GracefulTeardownTimeout);
        await StopAsync(teardownCancellation.Token).ConfigureAwait(false);
        commandGate.Dispose();
    }

    private async Task ConnectCoreAsync(CancellationToken cancellationToken)
    {
        var audioFormat = CreateDefaultAudioFormat();
        var encryption = options.EncryptAudio
            ? RaopSenderEncryptionSession.CreateBundledCompatibilitySession()
            : null;
        tcpClient = new TcpClient(target.Address.AddressFamily) { NoDelay = true };
        await tcpClient.ConnectAsync(target.Address, target.RtspPort, cancellationToken).ConfigureAwait(false);
        rtspConnection = new RaopRtspConnection(tcpClient.GetStream(), CreateRtspUri());

        var anyAddress = target.Address.AddressFamily == AddressFamily.InterNetworkV6 ? IPAddress.IPv6Any : IPAddress.Any;
        dataClient = new UdpClient(new IPEndPoint(anyAddress, 0));
        controlClient = new UdpClient(new IPEndPoint(anyAddress, 0));
        timingClient = new UdpClient(new IPEndPoint(anyAddress, 0));

        IReadOnlyDictionary<string, string>? optionsHeaders = null;
        if (options.SendAppleChallenge)
        {
            optionsHeaders = new Dictionary<string, string>
            {
                ["Apple-Challenge"] = Convert.ToBase64String(RandomNumberGenerator.GetBytes(16)).TrimEnd('=')
            };
        }

        EnsureOk("OPTIONS", await SendRtspAsync("OPTIONS", optionsHeaders, string.Empty, cancellationToken).ConfigureAwait(false));
        EnsureOk(
            "ANNOUNCE",
            await SendRtspAsync(
                "ANNOUNCE",
                new Dictionary<string, string> { ["Content-Type"] = "application/sdp" },
                RaopSenderSdp.CreateAnnouncement(audioFormat, encryption),
                cancellationToken).ConfigureAwait(false));

        var controlPort = ((IPEndPoint)controlClient.Client.LocalEndPoint!).Port;
        var timingPort = ((IPEndPoint)timingClient.Client.LocalEndPoint!).Port;
        var setup = await SendRtspAsync(
            "SETUP",
            new Dictionary<string, string>
            {
                ["Transport"] = string.Create(
                    CultureInfo.InvariantCulture,
                    $"RTP/AVP/UDP;unicast;mode=record;control_port={controlPort};timing_port={timingPort}")
            },
            string.Empty,
            cancellationToken).ConfigureAwait(false);
        EnsureOk("SETUP", setup);
        if (!RaopTransport.TryParseServerPorts(setup.GetHeader("Transport"), out var transport, out var transportError)
            || transport is null)
        {
            throw new InvalidOperationException(transportError ?? "RTSP SETUP returned an invalid Transport header.");
        }

        rtspSessionId = setup.GetHeader("Session");
        var randomState = RandomNumberGenerator.GetBytes(10);
        var initialSequenceNumber = BinaryPrimitives.ReadUInt16BigEndian(randomState.AsSpan(0, 2));
        var initialRtpTimestamp = BinaryPrimitives.ReadUInt32BigEndian(randomState.AsSpan(2, 4));
        var ssrc = BinaryPrimitives.ReadUInt32BigEndian(randomState.AsSpan(6, 4));
        var record = await SendRtspAsync(
            "RECORD",
            new Dictionary<string, string>
            {
                ["RTP-Info"] = string.Create(CultureInfo.InvariantCulture, $"seq={initialSequenceNumber};rtptime={initialRtpTimestamp}")
            },
            string.Empty,
            cancellationToken).ConfigureAwait(false);
        EnsureOk("RECORD", record);

        var audioLatencyFrames = RaopTransport.ParseAudioLatency(record.GetHeader("Audio-Latency"), out var usedFallback);
        if (usedFallback)
        {
            logger.Log("warning", LogStages.Sender, "raop_sender_audio_latency_fallback", new Dictionary<string, object?>
            {
                ["audioLatencyFrames"] = audioLatencyFrames
            }, remoteIp: target.Address.ToString());
        }

        Session = new RaopSenderSession(
            audioFormat,
            transport.DataPort,
            transport.ControlPort,
            transport.TimingPort,
            audioLatencyFrames,
            initialSequenceNumber,
            initialRtpTimestamp,
            ssrc,
            encryption);
        timingChannel = new RaopTimingChannel(
            controlClient,
            timingClient,
            target.Address,
            Session,
            new RaopNtpClock(senderClock),
            logger);
        timingChannel.Start();

        logger.Log("information", LogStages.Sender, "raop_sender_connected", new Dictionary<string, object?>
        {
            ["rtspPort"] = target.RtspPort,
            ["dataPort"] = transport.DataPort,
            ["controlPort"] = transport.ControlPort,
            ["timingPort"] = transport.TimingPort,
            ["audioLatencyFrames"] = audioLatencyFrames,
            ["samplesPerFrame"] = audioFormat.SamplesPerFrame,
            ["encrypted"] = options.EncryptAudio,
            ["appleChallenge"] = options.SendAppleChallenge
        }, remoteIp: target.Address.ToString());
    }

    private async Task PaceBeforePacketAsync(RaopSenderSession session, CancellationToken cancellationToken)
    {
        if (sentFrames < session.AudioLatencyFrames)
        {
            return;
        }

        pacingStartTimestamp ??= senderClock.GetTimestamp();
        var pacedFrames = sentFrames - session.AudioLatencyFrames;
        var targetElapsedSeconds = (double)pacedFrames / session.Format.SampleRate;
        var targetTimestamp = pacingStartTimestamp.Value + (long)(targetElapsedSeconds * senderClock.TimestampFrequency);
        while (true)
        {
            var remainingTicks = targetTimestamp - senderClock.GetTimestamp();
            if (remainingTicks <= 0)
            {
                return;
            }

            var delay = TimeSpan.FromSeconds((double)remainingTicks / senderClock.TimestampFrequency);
            await Task.Delay(delay, cancellationToken).ConfigureAwait(false);
        }
    }

    private async Task SendControlRequestAsync(
        string method,
        IReadOnlyDictionary<string, string>? headers,
        string body,
        CancellationToken cancellationToken)
    {
        await commandGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            EnsureOk(method, await SendRtspAsync(method, headers, body, cancellationToken).ConfigureAwait(false));
        }
        finally
        {
            commandGate.Release();
        }
    }

    private Task<RaopRtspResponse> SendRtspAsync(
        string method,
        IReadOnlyDictionary<string, string>? headers,
        string body,
        CancellationToken cancellationToken)
    {
        var connection = rtspConnection ?? throw new InvalidOperationException("RAOP sender RTSP connection is unavailable.");
        Dictionary<string, string>? requestHeaders = null;
        if ((headers?.Count ?? 0) > 0 || !string.IsNullOrWhiteSpace(rtspSessionId))
        {
            requestHeaders = headers is null
                ? new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
                : new Dictionary<string, string>(headers, StringComparer.OrdinalIgnoreCase);
            if (!string.IsNullOrWhiteSpace(rtspSessionId))
            {
                requestHeaders["Session"] = rtspSessionId;
            }
        }

        return connection.SendAsync(method, requestHeaders, body, cancellationToken);
    }

    private async ValueTask ReleaseResourcesAsync()
    {
        if (timingChannel is not null)
        {
            await timingChannel.DisposeAsync().ConfigureAwait(false);
            timingChannel = null;
        }

        dataClient?.Dispose();
        controlClient?.Dispose();
        timingClient?.Dispose();
        tcpClient?.Dispose();
        dataClient = null;
        controlClient = null;
        timingClient = null;
        tcpClient = null;
        rtspConnection = null;
        rtspSessionId = null;
        Session = null;
        sentFrames = 0;
        pacingStartTimestamp = null;
    }

    private static void EnsureOk(string method, RaopRtspResponse response)
    {
        if (response.StatusCode is < 200 or >= 300)
        {
            throw new InvalidOperationException($"RAOP target rejected {method} with RTSP status {response.StatusCode}.");
        }
    }

    private string CreateRtspUri()
    {
        var host = target.Address.AddressFamily == AddressFamily.InterNetworkV6
            ? $"[{target.Address}]"
            : target.Address.ToString();
        return string.Create(CultureInfo.InvariantCulture, $"rtsp://{host}:{target.RtspPort}/stream");
    }

    private static RaopAudioFormat CreateDefaultAudioFormat()
    {
        var fmtp = RaopFmtp.Parse("96 352 0 16 40 10 14 2 255 0 0 44100");
        return RaopAudioFormat.TryCreate(fmtp, out var format, out var error) && format is not null
            ? format
            : throw new InvalidOperationException(error ?? "Default RAOP sender format is invalid.");
    }
}

internal sealed record RaopRtspResponse(
    int StatusCode,
    string ReasonPhrase,
    IReadOnlyDictionary<string, string> Headers,
    byte[] BodyBytes)
{
    public string? GetHeader(string name) => Headers.TryGetValue(name, out var value) ? value : null;
}

internal sealed class RaopRtspConnection(Stream stream, string requestUri)
{
    private const int MaxHeaderBytes = 64 * 1024;
    private const int MaxBodyBytes = 1024 * 1024;
    private static readonly TimeSpan ResponseTimeout = TimeSpan.FromSeconds(30);
    private int cseq;

    public async Task<RaopRtspResponse> SendAsync(
        string method,
        IReadOnlyDictionary<string, string>? headers,
        string body,
        CancellationToken cancellationToken)
    {
        var bodyBytes = Encoding.UTF8.GetBytes(body);
        var requestCseq = Interlocked.Increment(ref cseq);
        var builder = new StringBuilder();
        builder.Append(method).Append(' ').Append(requestUri).Append(" RTSP/1.0\r\n");
        builder.Append("CSeq: ").Append(requestCseq.ToString(CultureInfo.InvariantCulture)).Append("\r\n");
        builder.Append("User-Agent: WinAirReceiver/0.4\r\n");
        if (headers is not null)
        {
            foreach (var (name, value) in headers)
            {
                builder.Append(name).Append(": ").Append(value).Append("\r\n");
            }
        }

        builder.Append("Content-Length: ").Append(bodyBytes.Length.ToString(CultureInfo.InvariantCulture)).Append("\r\n\r\n");
        await stream.WriteAsync(Encoding.UTF8.GetBytes(builder.ToString()), cancellationToken).ConfigureAwait(false);
        if (bodyBytes.Length > 0)
        {
            await stream.WriteAsync(bodyBytes, cancellationToken).ConfigureAwait(false);
        }

        await stream.FlushAsync(cancellationToken).ConfigureAwait(false);
        var response = await ReadResponseAsync(cancellationToken).ConfigureAwait(false);
        if (response.GetHeader("CSeq") is { } responseCseq
            && (!int.TryParse(responseCseq, NumberStyles.None, CultureInfo.InvariantCulture, out var parsedCseq)
                || parsedCseq != requestCseq))
        {
            throw new InvalidOperationException("RAOP target returned a mismatched RTSP CSeq.");
        }

        return response;
    }

    private async Task<RaopRtspResponse> ReadResponseAsync(CancellationToken cancellationToken)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(ResponseTimeout);
        var headerBytes = new List<byte>();
        var singleByte = new byte[1];
        while (!EndsWithHeaderSeparator(headerBytes))
        {
            int read;
            try
            {
                read = await stream.ReadAsync(singleByte, timeout.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
                throw new IOException("RAOP target RTSP response timed out.");
            }

            if (read == 0)
            {
                throw new IOException("RAOP target closed the RTSP connection mid-response.");
            }

            headerBytes.Add(singleByte[0]);
            if (headerBytes.Count > MaxHeaderBytes)
            {
                throw new InvalidOperationException("RAOP target RTSP response header is too large.");
            }
        }

        var headerText = Encoding.UTF8.GetString(headerBytes.ToArray()).TrimEnd('\r', '\n');
        var lines = headerText.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n');
        var statusParts = lines[0].Split(' ', 3, StringSplitOptions.RemoveEmptyEntries);
        if (statusParts.Length < 2
            || !string.Equals(statusParts[0], "RTSP/1.0", StringComparison.OrdinalIgnoreCase)
            || !int.TryParse(statusParts[1], NumberStyles.None, CultureInfo.InvariantCulture, out var statusCode)
            || statusCode is < 100 or > 999)
        {
            throw new InvalidOperationException("RAOP target returned an invalid RTSP status line.");
        }

        var headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        for (var index = 1; index < lines.Length; index++)
        {
            var separator = lines[index].IndexOf(':');
            if (separator <= 0)
            {
                throw new InvalidOperationException("RAOP target returned an invalid RTSP header.");
            }

            headers[lines[index][..separator].Trim()] = lines[index][(separator + 1)..].Trim();
        }

        var contentLength = 0;
        if (headers.TryGetValue("Content-Length", out var contentLengthText)
            && (!int.TryParse(contentLengthText, NumberStyles.None, CultureInfo.InvariantCulture, out contentLength)
                || contentLength is < 0 or > MaxBodyBytes))
        {
            throw new InvalidOperationException("RAOP target returned an invalid RTSP Content-Length.");
        }

        var body = new byte[contentLength];
        if (body.Length > 0)
        {
            try
            {
                await stream.ReadExactlyAsync(body, timeout.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
                throw new IOException("RAOP target RTSP body timed out.");
            }
            catch (EndOfStreamException ex)
            {
                throw new IOException("RAOP target closed the RTSP connection mid-body.", ex);
            }
        }

        return new RaopRtspResponse(
            statusCode,
            statusParts.Length == 3 ? statusParts[2] : string.Empty,
            headers,
            body);
    }

    private static bool EndsWithHeaderSeparator(IReadOnlyList<byte> bytes)
    {
        var count = bytes.Count;
        return count >= 4
            && bytes[count - 4] == '\r'
            && bytes[count - 3] == '\n'
            && bytes[count - 2] == '\r'
            && bytes[count - 1] == '\n';
    }
}
