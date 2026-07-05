// SPDX-License-Identifier: GPL-3.0-or-later

namespace WinAirReceiver.Alac;

public sealed record AlacPcmBuffer(
    byte[] InterleavedLittleEndianBytes,
    int BitsPerSample,
    int BytesPerSample,
    int SampleCount,
    int ChannelCount,
    bool IsInterleaved,
    bool IsLittleEndian,
    IReadOnlyList<AlacPcmChannelStatistics> ChannelStatistics);

public sealed record AlacPcmChannelStatistics(
    int ChannelIndex,
    int MinimumSample,
    int MaximumSample,
    int PeakAbsoluteSample,
    double MeanSample,
    int ZeroSampleCount,
    int FirstSample,
    int LastSample);

public sealed record AlacDecodeResult(
    AlacFrameMetadata Metadata,
    AlacPcmBuffer Pcm,
    int BitsConsumed);
