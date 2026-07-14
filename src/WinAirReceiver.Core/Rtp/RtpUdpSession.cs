// SPDX-License-Identifier: GPL-3.0-or-later

using System.Diagnostics;
using System.Net.Sockets;
using WinAirReceiver.Alac;
using WinAirReceiver.Audio;
using WinAirReceiver.Diagnostics;
using WinAirReceiver.Raop;
using WinAirReceiver.Rtsp;

namespace WinAirReceiver.Rtp;

internal sealed class RtpUdpSession : IDisposable
{
    private const int InitialPacketLogCount = 20;
    private const int PacketLogInterval = 100;
    private static readonly TimeSpan ReceiverStopWait = TimeSpan.FromSeconds(1);

    private readonly CancellationTokenSource cancellation = new();
    private readonly IStructuredLogger logger;
    private readonly string sessionId;
    private readonly string? rtspRemoteIp;
    private readonly RaopAudioStreamContext? audioStream;
    private readonly IPcmAudioSink? audioSink;
    private readonly Action<RtspRuntimeActivity>? runtimeActivitySink;
    private readonly IPipelineMetricsSink? pipelineMetricsSink;
    private readonly Task[] receiverTasks;
    private int disposed;
    private long playbackProblemCount;
    private long runtimeActivityProblemCount;
    private bool hasPreviousAudioSequence;
    private ushort previousAudioSequence;
    private bool hasPreviousTransit;
    private int previousTransit;
    private double jitterRtpTicks;

    public RtpUdpSession(
        UdpClient dataClient,
        UdpClient controlClient,
        UdpClient timingClient,
        IStructuredLogger logger,
        string sessionId,
        string? rtspRemoteIp,
        RaopAudioStreamContext? audioStream,
        IPcmAudioSink? audioSink = null,
        Action<RtspRuntimeActivity>? runtimeActivitySink = null,
        IPipelineMetricsSink? pipelineMetricsSink = null)
    {
        this.logger = logger;
        this.sessionId = sessionId;
        this.rtspRemoteIp = rtspRemoteIp;
        this.audioStream = audioStream;
        this.audioSink = audioSink;
        this.runtimeActivitySink = runtimeActivitySink;
        this.pipelineMetricsSink = pipelineMetricsSink;

        receiverTasks =
        [
            Task.Run(() => ReceiveLoopAsync("data", dataClient, cancellation.Token), CancellationToken.None),
            Task.Run(() => ReceiveLoopAsync("control", controlClient, cancellation.Token), CancellationToken.None),
            Task.Run(() => ReceiveLoopAsync("timing", timingClient, cancellation.Token), CancellationToken.None)
        ];

        logger.Log("information", LogStages.Rtp, "rtp_udp_receivers_started", new Dictionary<string, object?>
        {
            ["dataPort"] = GetLocalPort(dataClient),
            ["controlPort"] = GetLocalPort(controlClient),
            ["timingPort"] = GetLocalPort(timingClient),
            ["raopAudioConfigured"] = audioStream is not null,
            ["raopDecryptReady"] = audioStream?.CanDecrypt,
            ["pcmAudioSink"] = audioSink?.Name
        }, sessionId, rtspRemoteIp);
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref disposed, 1) != 0)
        {
            return;
        }

        cancellation.Cancel();
        var stopped = false;
        try
        {
            stopped = Task.WaitAll(receiverTasks, ReceiverStopWait);
        }
        catch (AggregateException ex)
        {
            logger.Log("warning", LogStages.Rtp, "rtp_udp_receivers_stop_failed", new Dictionary<string, object?>
            {
                ["message"] = ex.Flatten().InnerExceptions.FirstOrDefault()?.Message ?? ex.Message
            }, sessionId, rtspRemoteIp);
        }

        if (stopped)
        {
            cancellation.Dispose();
        }
        else
        {
            logger.Log("warning", LogStages.Rtp, "rtp_udp_receivers_stop_timeout", new Dictionary<string, object?>
            {
                ["waitMilliseconds"] = ReceiverStopWait.TotalMilliseconds
            }, sessionId, rtspRemoteIp);
        }
    }

    private async Task ReceiveLoopAsync(string channel, UdpClient client, CancellationToken cancellationToken)
    {
        var packetCount = 0L;
        var localPort = GetLocalPort(client);

        try
        {
            while (!cancellationToken.IsCancellationRequested)
            {
                UdpReceiveResult result;
                try
                {
                    result = await client.ReceiveAsync(cancellationToken).ConfigureAwait(false);
                }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                {
                    break;
                }
                catch (ObjectDisposedException) when (cancellationToken.IsCancellationRequested)
                {
                    break;
                }
                catch (SocketException) when (cancellationToken.IsCancellationRequested)
                {
                    break;
                }

                packetCount++;
                NotifyRuntimeActivity(channel);
                var audioResult = ProcessAudioPacket(channel, result.Buffer);
                if (ShouldLogPacket(packetCount))
                {
                    LogPacket(channel, localPort, packetCount, result, audioResult);
                }
            }
        }
        catch (ObjectDisposedException) when (cancellationToken.IsCancellationRequested)
        {
        }
        catch (SocketException ex)
        {
            logger.Log("warning", LogStages.Rtp, "rtp_udp_receiver_socket_error", new Dictionary<string, object?>
            {
                ["channel"] = channel,
                ["localPort"] = localPort,
                ["packetCount"] = packetCount,
                ["socketError"] = ex.SocketErrorCode.ToString(),
                ["message"] = ex.Message
            }, sessionId, rtspRemoteIp);
        }
        catch (Exception ex) when (ex is IOException or InvalidOperationException)
        {
            logger.Log("warning", LogStages.Rtp, "rtp_udp_receiver_failed", new Dictionary<string, object?>
            {
                ["channel"] = channel,
                ["localPort"] = localPort,
                ["packetCount"] = packetCount,
                ["message"] = ex.Message
            }, sessionId, rtspRemoteIp);
        }
        catch (Exception ex)
        {
            logger.Log("error", LogStages.Rtp, "rtp_udp_receiver_failed", new Dictionary<string, object?>
            {
                ["channel"] = channel,
                ["localPort"] = localPort,
                ["packetCount"] = packetCount,
                ["exceptionType"] = ex.GetType().Name,
                ["message"] = ex.Message
            }, sessionId, rtspRemoteIp);
        }
        finally
        {
            logger.Log("information", LogStages.Rtp, "rtp_udp_receiver_stopped", new Dictionary<string, object?>
            {
                ["channel"] = channel,
                ["localPort"] = localPort,
                ["packetCount"] = packetCount
            }, sessionId, rtspRemoteIp);
        }
    }

    private void NotifyRuntimeActivity(string channel)
    {
        if (channel != "data" || runtimeActivitySink is null)
        {
            return;
        }

        try
        {
            runtimeActivitySink(new RtspRuntimeActivity("rtp_data_packet", DateTimeOffset.UtcNow));
        }
        catch (Exception ex) when (ex is InvalidOperationException or ObjectDisposedException)
        {
            var problemCount = Interlocked.Increment(ref runtimeActivityProblemCount);
            if (ShouldLogPacket(problemCount))
            {
                logger.Log("warning", LogStages.Rtp, "rtp_runtime_activity_sink_failed", new Dictionary<string, object?>
                {
                    ["message"] = ex.Message
                }, sessionId, rtspRemoteIp);
            }
        }
    }

    private RaopAudioProcessingResult? ProcessAudioPacket(string channel, byte[] packet)
    {
        if (channel != "data" || audioStream is null)
        {
            return null;
        }

        if (!RtpPacketHeader.TryParse(packet, out var header)
            || !RtpPacketHeader.TryGetPayloadRange(packet, out _, out var payloadOffset, out var payloadLength))
        {
            pipelineMetricsSink?.RecordDecodeError();
            return new RaopAudioProcessingResult("invalid_rtp_packet", null, null, null);
        }

        if (header.PayloadType != audioStream.Format.PayloadType)
        {
            return new RaopAudioProcessingResult("payload_type_mismatch", null, null, null);
        }

        RecordReceivedAudioPacket(header);

        if (!audioStream.CanDecrypt)
        {
            pipelineMetricsSink?.RecordDecodeError();
            return new RaopAudioProcessingResult(audioStream.DecryptUnavailableReason, null, null, null);
        }

        try
        {
            var diagnostics = audioStream.DecodePayload(packet.AsSpan(payloadOffset, payloadLength));
            if (diagnostics.Pcm is null)
            {
                pipelineMetricsSink?.RecordDecodeError();
            }

            var playback = diagnostics.Pcm is { } decodedPcm ? WritePcmToSink(decodedPcm.Pcm, audioStream.Format) : null;
            return new RaopAudioProcessingResult(null, null, diagnostics, playback);
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or System.Security.Cryptography.CryptographicException)
        {
            pipelineMetricsSink?.RecordDecodeError();
            return new RaopAudioProcessingResult("decrypt_or_decode_failed", ex.Message, null, null);
        }
    }

    private void RecordReceivedAudioPacket(RtpPacketHeader header)
    {
        if (pipelineMetricsSink is null || audioStream is null)
        {
            return;
        }

        pipelineMetricsSink.RecordPacketReceived();

        if (!hasPreviousAudioSequence)
        {
            previousAudioSequence = header.SequenceNumber;
            hasPreviousAudioSequence = true;
            UpdateJitter(header);
            return;
        }

        var sequenceDelta = (ushort)(header.SequenceNumber - previousAudioSequence);
        if (sequenceDelta is > 0 and < 0x8000)
        {
            pipelineMetricsSink.RecordPacketLost(sequenceDelta - 1);
            previousAudioSequence = header.SequenceNumber;
            UpdateJitter(header);
        }
    }

    private void UpdateJitter(RtpPacketHeader header)
    {
        if (audioStream is null || pipelineMetricsSink is null)
        {
            return;
        }

        var sampleRate = audioStream.Format.SampleRate;
        var stopwatchTimestamp = Stopwatch.GetTimestamp();
        var elapsedSeconds = stopwatchTimestamp / Stopwatch.Frequency;
        var remainingStopwatchTicks = stopwatchTimestamp % Stopwatch.Frequency;
        var arrivalTimestamp = unchecked((uint)((elapsedSeconds * sampleRate)
            + ((remainingStopwatchTicks * (long)sampleRate) / Stopwatch.Frequency)));
        var transit = unchecked((int)(arrivalTimestamp - header.Timestamp));
        if (hasPreviousTransit)
        {
            var transitDelta = unchecked(transit - previousTransit);
            var absoluteTransitDelta = Math.Abs((double)transitDelta);
            jitterRtpTicks += (absoluteTransitDelta - jitterRtpTicks) / 16.0;
            pipelineMetricsSink.UpdateJitter(TimeSpan.FromSeconds(jitterRtpTicks / sampleRate));
        }

        previousTransit = transit;
        hasPreviousTransit = true;
    }

    private PcmAudioSinkWriteResult? WritePcmToSink(AlacPcmBuffer pcm, RaopAudioFormat format)
    {
        if (audioSink is null)
        {
            return null;
        }

        PcmAudioSinkWriteResult result;
        try
        {
            result = audioSink.Write(pcm, format);
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or ObjectDisposedException)
        {
            result = new PcmAudioSinkWriteResult(
                Accepted: false,
                FramesSubmitted: 0,
                BytesSubmitted: 0,
                FramesDropped: pcm.SampleCount,
                BytesDropped: pcm.InterleavedLittleEndianBytes.Length,
                AvailableFrames: null,
                PaddingFrames: null,
                Error: ex.Message);
        }

        if (!result.Accepted || result.Error is not null || result.FramesDropped > 0)
        {
            pipelineMetricsSink?.RecordUnderrun();
            var problemCount = Interlocked.Increment(ref playbackProblemCount);
            if (ShouldLogPacket(problemCount))
            {
                logger.Log("warning", LogStages.Audio, "audio_playback_write_problem", new Dictionary<string, object?>
                {
                    ["sink"] = audioSink.Name,
                    ["accepted"] = result.Accepted,
                    ["framesSubmitted"] = result.FramesSubmitted,
                    ["bytesSubmitted"] = result.BytesSubmitted,
                    ["framesDropped"] = result.FramesDropped,
                    ["bytesDropped"] = result.BytesDropped,
                    ["availableFrames"] = result.AvailableFrames,
                    ["paddingFrames"] = result.PaddingFrames,
                    ["error"] = result.Error
                }, sessionId, rtspRemoteIp);
            }
        }

        pipelineMetricsSink?.UpdateBufferOccupancy(result.PaddingFrames);

        return result;
    }

    private void LogPacket(string channel, int? localPort, long packetCount, UdpReceiveResult result, RaopAudioProcessingResult? audioResult)
    {
        var remoteEndpoint = result.RemoteEndPoint;
        var details = new Dictionary<string, object?>
        {
            ["channel"] = channel,
            ["localPort"] = localPort,
            ["packetCount"] = packetCount,
            ["bytes"] = result.Buffer.Length,
            ["remoteEndpoint"] = remoteEndpoint.ToString()
        };

        if (RtpPacketHeader.TryParse(result.Buffer, out var header))
        {
            details["rtpHeaderValid"] = true;
            details["rtpVersion"] = header.Version;
            details["rtpPadding"] = header.Padding;
            details["rtpExtension"] = header.Extension;
            details["rtpCsrcCount"] = header.CsrcCount;
            details["rtpMarker"] = header.Marker;
            details["rtpPayloadType"] = header.PayloadType;
            details["rtpSequenceNumber"] = header.SequenceNumber;
            details["rtpTimestamp"] = header.Timestamp;
            details["rtpSsrc"] = header.Ssrc;

            if (RtpPacketHeader.TryGetPayloadRange(result.Buffer, out _, out var payloadOffset, out var payloadLength))
            {
                details["rtpPayloadRangeValid"] = true;
                details["rtpPayloadOffset"] = payloadOffset;
                details["rtpPayloadBytes"] = payloadLength;

                if (channel == "data" && audioStream is not null)
                {
                    AddRaopAudioDiagnostics(details, header, audioResult);
                }
            }
            else
            {
                details["rtpPayloadRangeValid"] = false;
            }
        }
        else
        {
            details["rtpHeaderValid"] = false;
        }

        logger.Log("information", LogStages.Rtp, "rtp_udp_packet", details, sessionId, remoteEndpoint.Address.ToString());
    }

    private void AddRaopAudioDiagnostics(Dictionary<string, object?> details, RtpPacketHeader header, RaopAudioProcessingResult? audioResult)
    {
        if (audioStream is null)
        {
            return;
        }

        details["raopAudioConfigured"] = true;
        details["raopExpectedPayloadType"] = audioStream.Format.PayloadType;
        details["raopPayloadTypeMatches"] = header.PayloadType == audioStream.Format.PayloadType;
        details["raopFormatSampleRate"] = audioStream.Format.SampleRate;
        details["raopFormatSampleSize"] = audioStream.Format.SampleSize;
        details["raopFormatChannels"] = audioStream.Format.Channels;
        details["raopFormatSamplesPerFrame"] = audioStream.Format.SamplesPerFrame;
        details["raopDecryptReady"] = audioStream.CanDecrypt;

        if (header.PayloadType != audioStream.Format.PayloadType)
        {
            details["raopDecodeSkipped"] = "payload_type_mismatch";
            return;
        }

        if (!audioStream.CanDecrypt)
        {
            details["raopDecodeSkipped"] = audioStream.DecryptUnavailableReason;
            return;
        }

        if (audioResult is null)
        {
            details["raopDecodeSkipped"] = "audio_processing_unavailable";
            return;
        }

        if (audioResult.DecodeSkipped is not null)
        {
            details["raopDecodeSkipped"] = audioResult.DecodeSkipped;
            details["raopDecodeError"] = audioResult.DecodeError;
            return;
        }

        if (audioResult.Diagnostics is not { } diagnostics)
        {
            details["raopDecodeSkipped"] = "audio_diagnostics_unavailable";
            return;
        }

        details["raopEncryptedBlockBytes"] = diagnostics.EncryptedBlockBytes;
        details["raopTrailingPlainBytes"] = diagnostics.TrailingPlainBytes;
        details["raopDecryptedFrameBytes"] = diagnostics.DecryptedFrameBytes;
        details["alacFrameHeaderValid"] = diagnostics.AlacMetadata is not null;
        if (diagnostics.AlacMetadata is { } metadata)
        {
            details["alacElementType"] = metadata.ElementType.ToString();
            details["alacChannelCount"] = metadata.ChannelCount;
            details["alacSampleCount"] = metadata.SampleCount;
            details["alacPartialFrame"] = metadata.IsPartialFrame;
            details["alacShiftedByteCount"] = metadata.ShiftedByteCount;
            details["alacCompressed"] = metadata.IsCompressed;
            details["alacInterlacingShift"] = metadata.InterlacingShift;
            details["alacInterlacingLeftWeight"] = metadata.InterlacingLeftWeight;
            details["alacPredictionType"] = metadata.PredictionType;
            details["alacPredictionQuantization"] = metadata.PredictionQuantization;
            details["alacRiceModifier"] = metadata.RiceModifier;
            details["alacPredictorCoefficientCount"] = metadata.PredictorCoefficientCount;
            details["alacHeaderBits"] = metadata.BitsConsumed;
            details["pcmExpectedBytes"] = metadata.ExpectedPcmBytes;
            details["pcmDecoded"] = diagnostics.Pcm is not null;
            if (diagnostics.Pcm is { } decodedPcm)
            {
                details["pcmBytes"] = decodedPcm.Pcm.InterleavedLittleEndianBytes.Length;
                details["pcmBitsPerSample"] = decodedPcm.Pcm.BitsPerSample;
                details["pcmBytesPerSample"] = decodedPcm.Pcm.BytesPerSample;
                details["pcmSampleCount"] = decodedPcm.Pcm.SampleCount;
                details["pcmChannelCount"] = decodedPcm.Pcm.ChannelCount;
                details["pcmInterleaved"] = decodedPcm.Pcm.IsInterleaved;
                details["pcmLittleEndian"] = decodedPcm.Pcm.IsLittleEndian;
                details["pcmDecodeBits"] = decodedPcm.BitsConsumed;
                details["pcmChannelMinimumSamples"] = decodedPcm.Pcm.ChannelStatistics.Select(static s => s.MinimumSample).ToArray();
                details["pcmChannelMaximumSamples"] = decodedPcm.Pcm.ChannelStatistics.Select(static s => s.MaximumSample).ToArray();
                details["pcmChannelPeakAbsoluteSamples"] = decodedPcm.Pcm.ChannelStatistics.Select(static s => s.PeakAbsoluteSample).ToArray();
                details["pcmChannelMeanSamples"] = decodedPcm.Pcm.ChannelStatistics.Select(static s => s.MeanSample).ToArray();
                details["pcmChannelZeroSampleCounts"] = decodedPcm.Pcm.ChannelStatistics.Select(static s => s.ZeroSampleCount).ToArray();
                details["pcmChannelFirstSamples"] = decodedPcm.Pcm.ChannelStatistics.Select(static s => s.FirstSample).ToArray();
                details["pcmChannelLastSamples"] = decodedPcm.Pcm.ChannelStatistics.Select(static s => s.LastSample).ToArray();
                AddPlaybackDiagnostics(details, audioResult.Playback);
            }
            else
            {
                details["pcmDecodeError"] = diagnostics.PcmError;
            }
        }
        else
        {
            details["alacFrameHeaderError"] = diagnostics.AlacError;
        }
    }

    private static void AddPlaybackDiagnostics(Dictionary<string, object?> details, PcmAudioSinkWriteResult? playback)
    {
        details["pcmPlaybackEnabled"] = playback is not null;
        if (playback is null)
        {
            return;
        }

        details["pcmPlaybackAccepted"] = playback.Accepted;
        details["pcmPlaybackFramesSubmitted"] = playback.FramesSubmitted;
        details["pcmPlaybackBytesSubmitted"] = playback.BytesSubmitted;
        details["pcmPlaybackFramesDropped"] = playback.FramesDropped;
        details["pcmPlaybackBytesDropped"] = playback.BytesDropped;
        details["pcmPlaybackAvailableFrames"] = playback.AvailableFrames;
        details["pcmPlaybackPaddingFrames"] = playback.PaddingFrames;
        details["pcmPlaybackError"] = playback.Error;
    }

    private static bool ShouldLogPacket(long packetCount)
    {
        return packetCount <= InitialPacketLogCount || packetCount % PacketLogInterval == 0;
    }

    private static int? GetLocalPort(UdpClient client)
    {
        try
        {
            return client.Client.LocalEndPoint is System.Net.IPEndPoint endpoint ? endpoint.Port : null;
        }
        catch (ObjectDisposedException)
        {
            return null;
        }
    }

    private sealed record RaopAudioProcessingResult(
        string? DecodeSkipped,
        string? DecodeError,
        RaopAudioPacketDiagnostics? Diagnostics,
        PcmAudioSinkWriteResult? Playback);
}
