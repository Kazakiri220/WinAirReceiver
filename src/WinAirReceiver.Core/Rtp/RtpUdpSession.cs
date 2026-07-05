// SPDX-License-Identifier: GPL-3.0-or-later

using System.Net.Sockets;
using WinAirReceiver.Diagnostics;
using WinAirReceiver.Raop;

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
    private readonly Task[] receiverTasks;
    private int disposed;

    public RtpUdpSession(
        UdpClient dataClient,
        UdpClient controlClient,
        UdpClient timingClient,
        IStructuredLogger logger,
        string sessionId,
        string? rtspRemoteIp,
        RaopAudioStreamContext? audioStream)
    {
        this.logger = logger;
        this.sessionId = sessionId;
        this.rtspRemoteIp = rtspRemoteIp;
        this.audioStream = audioStream;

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
            ["raopDecryptReady"] = audioStream?.CanDecrypt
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
                if (ShouldLogPacket(packetCount))
                {
                    LogPacket(channel, localPort, packetCount, result);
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

    private void LogPacket(string channel, int? localPort, long packetCount, UdpReceiveResult result)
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
                    AddRaopAudioDiagnostics(details, header, result.Buffer.AsSpan(payloadOffset, payloadLength));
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

    private void AddRaopAudioDiagnostics(Dictionary<string, object?> details, RtpPacketHeader header, ReadOnlySpan<byte> payload)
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

        try
        {
            var diagnostics = audioStream.DecodePayload(payload);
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
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or System.Security.Cryptography.CryptographicException)
        {
            details["raopDecodeSkipped"] = "decrypt_or_decode_failed";
            details["raopDecodeError"] = ex.Message;
        }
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
}
