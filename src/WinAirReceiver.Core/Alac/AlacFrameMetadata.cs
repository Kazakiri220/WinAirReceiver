// SPDX-License-Identifier: GPL-3.0-or-later

namespace WinAirReceiver.Alac;

public enum AlacChannelElementType
{
    SingleChannel = 0,
    ChannelPair = 1,
    Coupling = 2,
    LowFrequency = 3,
    DataStream = 4,
    ProgramConfig = 5,
    Fill = 6,
    End = 7
}

public sealed record AlacFrameMetadata(
    AlacChannelElementType ElementType,
    int ElementInstanceTag,
    int ChannelCount,
    int SampleCount,
    bool IsPartialFrame,
    int ShiftedByteCount,
    bool IsCompressed,
    int? InterlacingShift,
    int? InterlacingLeftWeight,
    int? PredictionType,
    int? PredictionQuantization,
    int? RiceModifier,
    int? PredictorCoefficientCount,
    int BitsConsumed,
    int ExpectedPcmBytes);
