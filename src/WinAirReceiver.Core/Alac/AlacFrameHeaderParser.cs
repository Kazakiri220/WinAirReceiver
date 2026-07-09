// SPDX-License-Identifier: GPL-3.0-or-later

using WinAirReceiver.Raop;

namespace WinAirReceiver.Alac;

public static class AlacFrameHeaderParser
{
    public static bool TryParse(ReadOnlySpan<byte> frame, RaopAudioFormat format, out AlacFrameMetadata? metadata, out string? error)
    {
        metadata = null;
        error = null;

        var reader = new AlacBitReader(frame);
        if (!reader.TryReadBits(3, out var elementTypeValue))
        {
            error = "ALAC frame is too short to contain an element type.";
            return false;
        }

        var elementType = (AlacChannelElementType)elementTypeValue;
        var channelCount = elementType switch
        {
            AlacChannelElementType.SingleChannel => 1,
            AlacChannelElementType.LowFrequency => 1,
            AlacChannelElementType.ChannelPair => 2,
            _ => 0
        };

        if (channelCount == 0)
        {
            error = $"Unsupported ALAC element type {elementType}.";
            return false;
        }

        if (!reader.TryReadBits(4, out var elementInstanceTag)
            || !reader.TryReadBits(12, out var unusedHeader)
            || !reader.TryReadBits(1, out var isPartialFrameValue)
            || !reader.TryReadBits(2, out var shiftedByteCountValue)
            || !reader.TryReadBits(1, out var notCompressedValue))
        {
            error = "ALAC frame is too short to contain the audio element header.";
            return false;
        }

        if (unusedHeader != 0)
        {
            error = "ALAC audio element reserved header bits are nonzero.";
            return false;
        }

        if (shiftedByteCountValue == 3)
        {
            error = "ALAC shifted byte count value 3 is invalid.";
            return false;
        }

        var isPartialFrame = isPartialFrameValue != 0;
        var sampleCount = format.SamplesPerFrame;
        if (isPartialFrame)
        {
            if (!reader.TryReadBits(32, out var explicitSampleCount))
            {
                error = "ALAC partial frame is missing its explicit sample count.";
                return false;
            }

            // The explicit count is attacker-chosen and sizes every decode buffer; a
            // partial frame can never carry more samples than the negotiated full frame.
            if (explicitSampleCount > (uint)Math.Max(0, format.SamplesPerFrame))
            {
                error = $"ALAC explicit sample count {explicitSampleCount} exceeds samples-per-frame {format.SamplesPerFrame}.";
                return false;
            }

            sampleCount = (int)explicitSampleCount;
        }

        var isCompressed = notCompressedValue == 0;
        int? interlacingShift = null;
        int? interlacingLeftWeight = null;
        int? predictionType = null;
        int? predictionQuantization = null;
        int? riceModifier = null;
        int? predictorCoefficientCount = null;

        if (isCompressed)
        {
            if (!reader.TryReadBits(8, out var interlacingShiftValue)
                || !reader.TryReadBits(8, out var interlacingLeftWeightValue))
            {
                error = "ALAC compressed frame is missing mix metadata.";
                return false;
            }

            interlacingShift = checked((int)interlacingShiftValue);
            interlacingLeftWeight = checked((int)interlacingLeftWeightValue);

            var totalPredictorCoefficientCount = 0;
            for (var channel = 0; channel < channelCount; channel++)
            {
                if (!reader.TryReadBits(4, out var predictionTypeValue)
                    || !reader.TryReadBits(4, out var predictionQuantizationValue)
                    || !reader.TryReadBits(3, out var riceModifierValue)
                    || !reader.TryReadBits(5, out var predictorCoefficientCountValue))
                {
                    error = "ALAC compressed frame is missing prediction metadata.";
                    return false;
                }

                if (channel == 0)
                {
                    predictionType = checked((int)predictionTypeValue);
                    predictionQuantization = checked((int)predictionQuantizationValue);
                    riceModifier = checked((int)riceModifierValue);
                    predictorCoefficientCount = checked((int)predictorCoefficientCountValue);
                }

                totalPredictorCoefficientCount += checked((int)predictorCoefficientCountValue);
                if (!reader.TrySkipBits(checked((int)predictorCoefficientCountValue) * 16))
                {
                    error = "ALAC compressed frame is missing predictor coefficients.";
                    return false;
                }
            }

            if (predictorCoefficientCount is null)
            {
                predictorCoefficientCount = totalPredictorCoefficientCount;
            }
        }

        var bytesPerSample = Math.Max(1, format.SampleSize / 8);
        var expectedPcmBytes = checked(sampleCount * channelCount * bytesPerSample);
        metadata = new AlacFrameMetadata(
            elementType,
            checked((int)elementInstanceTag),
            channelCount,
            sampleCount,
            isPartialFrame,
            checked((int)shiftedByteCountValue),
            isCompressed,
            interlacingShift,
            interlacingLeftWeight,
            predictionType,
            predictionQuantization,
            riceModifier,
            predictorCoefficientCount,
            reader.BitsConsumed,
            expectedPcmBytes);

        return true;
    }
}

internal ref struct AlacBitReader
{
    private readonly ReadOnlySpan<byte> bytes;
    private int bitOffset;

    public AlacBitReader(ReadOnlySpan<byte> bytes)
    {
        this.bytes = bytes;
        bitOffset = 0;
    }

    public int BitsConsumed => bitOffset;

    public bool TryReadBits(int count, out uint value)
    {
        value = 0;
        if (count < 0 || count > 32 || bitOffset + count > bytes.Length * 8)
        {
            return false;
        }

        for (var i = 0; i < count; i++)
        {
            var absoluteBit = bitOffset + i;
            var byteIndex = absoluteBit / 8;
            var shift = 7 - (absoluteBit % 8);
            value = (value << 1) | (uint)((bytes[byteIndex] >> shift) & 0x01);
        }

        bitOffset += count;
        return true;
    }

    public bool TryReadSignedBits(int count, out int value)
    {
        value = 0;
        if (count <= 0 || count > 32 || !TryReadBits(count, out var unsignedValue))
        {
            return false;
        }

        value = count == 32
            ? unchecked((int)unsignedValue)
            : SignExtend(unsignedValue, count);
        return true;
    }

    public bool TrySkipBits(int count)
    {
        if (count < 0 || bitOffset + count > bytes.Length * 8)
        {
            return false;
        }

        bitOffset += count;
        return true;
    }

    public void RewindBits(int count)
    {
        if (count < 0 || bitOffset - count < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(count), "Cannot rewind before the start of the ALAC frame.");
        }

        bitOffset -= count;
    }

    private static int SignExtend(uint value, int bits)
    {
        var shift = 32 - bits;
        return unchecked((int)(value << shift)) >> shift;
    }
}
