// SPDX-License-Identifier: GPL-3.0-or-later

using System.Buffers.Binary;
using System.Numerics;
using WinAirReceiver.Raop;

namespace WinAirReceiver.Alac;

public static class AlacFrameDecoder
{
    private const int SupportedSampleSize = 16;
    private const int MaxRicePrefix = 9;
    private const int MaxZeroRunBits = 16;
    private const int AdaptiveThreshold = 128;
    private const int HistoryOffset = 16;
    private const int HistoryDenominatorShift = 6;
    private const int HistoryScaleShift = 9;

    public static bool TryDecode(ReadOnlySpan<byte> frame, RaopAudioFormat format, out AlacDecodeResult? result, out string? error)
    {
        result = null;
        error = null;

        if (format.SampleSize != SupportedSampleSize)
        {
            error = $"ALAC PCM decoding currently supports {SupportedSampleSize}-bit samples only.";
            return false;
        }

        var reader = new AlacBitReader(frame);
        if (!TryReadFrameHeader(ref reader, format, out var metadata, out var compressedHeader, out error) || metadata is null)
        {
            return false;
        }

        if (metadata.ChannelCount != format.Channels)
        {
            error = $"ALAC frame channel count {metadata.ChannelCount} does not match negotiated channel count {format.Channels}.";
            return false;
        }

        int[][] channels;
        if (metadata.IsCompressed)
        {
            if (compressedHeader is null)
            {
                error = "ALAC compressed frame is missing compressed header state.";
                return false;
            }

            if (!TryDecodeCompressedSamples(ref reader, format, metadata, compressedHeader, out channels, out error))
            {
                return false;
            }
        }
        else if (!TryDecodeUncompressedSamples(ref reader, metadata, format, out channels, out error))
        {
            return false;
        }

        var pcm = CreatePcmBuffer(channels, metadata);
        result = new AlacDecodeResult(metadata, pcm, reader.BitsConsumed);
        return true;
    }

    private static bool TryReadFrameHeader(
        ref AlacBitReader reader,
        RaopAudioFormat format,
        out AlacFrameMetadata? metadata,
        out CompressedFrameHeader? compressedHeader,
        out string? error)
    {
        metadata = null;
        compressedHeader = null;
        error = null;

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

            sampleCount = checked((int)explicitSampleCount);
        }

        var isCompressed = notCompressedValue == 0;
        int? interlacingShift = null;
        int? interlacingLeftWeight = null;
        int? firstPredictionType = null;
        int? firstPredictionQuantization = null;
        int? firstRiceModifier = null;
        int? firstPredictorCoefficientCount = null;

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

            var channelHeaders = new ChannelPredictionHeader[channelCount];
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

                var predictorCoefficientCount = checked((int)predictorCoefficientCountValue);
                var coefficients = new short[predictorCoefficientCount];
                for (var i = 0; i < coefficients.Length; i++)
                {
                    if (!reader.TryReadBits(16, out var coefficient))
                    {
                        error = "ALAC compressed frame is missing predictor coefficients.";
                        return false;
                    }

                    coefficients[i] = unchecked((short)coefficient);
                }

                var channelHeader = new ChannelPredictionHeader(
                    checked((int)predictionTypeValue),
                    checked((int)predictionQuantizationValue),
                    checked((int)riceModifierValue),
                    predictorCoefficientCount,
                    coefficients);

                channelHeaders[channel] = channelHeader;
                if (channel == 0)
                {
                    firstPredictionType = channelHeader.PredictionType;
                    firstPredictionQuantization = channelHeader.PredictionQuantization;
                    firstRiceModifier = channelHeader.RiceModifier;
                    firstPredictorCoefficientCount = channelHeader.PredictorCoefficientCount;
                }
            }

            compressedHeader = new CompressedFrameHeader(interlacingShift.Value, interlacingLeftWeight.Value, channelHeaders);
        }

        var bytesPerSample = Math.Max(1, (format.SampleSize + 7) / 8);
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
            firstPredictionType,
            firstPredictionQuantization,
            firstRiceModifier,
            firstPredictorCoefficientCount,
            reader.BitsConsumed,
            expectedPcmBytes);

        return true;
    }

    private static bool TryDecodeUncompressedSamples(
        ref AlacBitReader reader,
        AlacFrameMetadata metadata,
        RaopAudioFormat format,
        out int[][] channels,
        out string? error)
    {
        channels = CreateChannelBuffers(metadata.ChannelCount, metadata.SampleCount);
        error = null;

        for (var sample = 0; sample < metadata.SampleCount; sample++)
        {
            for (var channel = 0; channel < metadata.ChannelCount; channel++)
            {
                if (!reader.TryReadSignedBits(format.SampleSize, out var value))
                {
                    error = "ALAC uncompressed frame ended before all PCM samples were read.";
                    return false;
                }

                channels[channel][sample] = SignExtend(value, format.SampleSize);
            }
        }

        return true;
    }

    private static bool TryDecodeCompressedSamples(
        ref AlacBitReader reader,
        RaopAudioFormat format,
        AlacFrameMetadata metadata,
        CompressedFrameHeader compressedHeader,
        out int[][] channels,
        out string? error)
    {
        channels = CreateChannelBuffers(metadata.ChannelCount, metadata.SampleCount);
        error = null;

        var extraBitsPerSample = metadata.ShiftedByteCount * 8;
        var entropySampleSize = format.SampleSize - extraBitsPerSample + metadata.ChannelCount - 1;
        if (entropySampleSize <= 0 || entropySampleSize > 32)
        {
            error = $"Unsupported ALAC entropy sample size {entropySampleSize}.";
            return false;
        }

        var shiftedBits = CreateChannelBuffers(metadata.ChannelCount, metadata.SampleCount);
        if (extraBitsPerSample > 0)
        {
            for (var sample = 0; sample < metadata.SampleCount; sample++)
            {
                for (var channel = 0; channel < metadata.ChannelCount; channel++)
                {
                    if (!reader.TryReadBits(extraBitsPerSample, out var shiftedValue))
                    {
                        error = "ALAC compressed frame ended before all shifted sample bytes were read.";
                        return false;
                    }

                    shiftedBits[channel][sample] = checked((int)shiftedValue);
                }
            }
        }

        for (var channel = 0; channel < metadata.ChannelCount; channel++)
        {
            var channelHeader = compressedHeader.ChannelHeaders[channel];
            if (channelHeader.PredictionType != 0)
            {
                error = $"Unsupported ALAC prediction type {channelHeader.PredictionType}.";
                return false;
            }

            if (channelHeader.PredictorCoefficientCount > 0 && channelHeader.PredictionQuantization <= 0)
            {
                error = "ALAC predictor quantization must be positive when predictor coefficients are present.";
                return false;
            }

            var riceHistoryMult = channelHeader.RiceModifier * format.Pb / 4;
            if (!TryDecodeEntropySamples(
                ref reader,
                metadata.SampleCount,
                entropySampleSize,
                format.Mb,
                riceHistoryMult,
                format.Kb,
                out var residuals,
                out error))
            {
                return false;
            }

            channels[channel] = ApplyPredictor(
                residuals,
                entropySampleSize,
                channelHeader.PredictionQuantization,
                channelHeader.Coefficients);
        }

        if (metadata.ChannelCount == 2 && compressedHeader.InterlacingLeftWeight != 0)
        {
            DecorrelateStereo(channels[0], channels[1], compressedHeader.InterlacingShift, compressedHeader.InterlacingLeftWeight);
        }

        if (extraBitsPerSample > 0)
        {
            var extraMask = (1 << extraBitsPerSample) - 1;
            for (var channel = 0; channel < metadata.ChannelCount; channel++)
            {
                for (var sample = 0; sample < metadata.SampleCount; sample++)
                {
                    var value = unchecked((channels[channel][sample] << extraBitsPerSample) | (shiftedBits[channel][sample] & extraMask));
                    channels[channel][sample] = SignExtend(value, format.SampleSize);
                }
            }
        }
        else
        {
            for (var channel = 0; channel < metadata.ChannelCount; channel++)
            {
                for (var sample = 0; sample < metadata.SampleCount; sample++)
                {
                    channels[channel][sample] = SignExtend(channels[channel][sample], format.SampleSize);
                }
            }
        }

        return true;
    }

    private static bool TryDecodeEntropySamples(
        ref AlacBitReader reader,
        int sampleCount,
        int sampleSize,
        int initialHistory,
        int historyMultiplier,
        int riceLimit,
        out int[] residuals,
        out string? error)
    {
        residuals = new int[sampleCount];
        error = null;

        var history = checked((uint)initialHistory);
        var signModifier = 0u;
        var writeIndex = 0;
        var limit = Math.Clamp(riceLimit, 0, 31);
        var readSampleBits = Math.Clamp(sampleSize, 1, 32);

        while (writeIndex < sampleCount)
        {
            var k = Math.Min(Log2((history >> HistoryScaleShift) + 3), limit);
            var m = (1u << k) - 1u;
            if (!TryReadRiceValue32(ref reader, m, k, readSampleBits, out var value, out error))
            {
                return false;
            }

            var adjustedValue = value + signModifier;
            residuals[writeIndex++] = DecodeSignedResidual(adjustedValue);
            signModifier = 0;

            history = unchecked(history + (uint)(adjustedValue * (uint)historyMultiplier) - ((history * (uint)historyMultiplier) >> HistoryScaleShift));
            if (value > 0xffff)
            {
                history = 0xffff;
            }

            if (history < AdaptiveThreshold && writeIndex < sampleCount)
            {
                var zeroRunK = LeadingZeroCount(history) - 24 + (int)((history + HistoryOffset) >> HistoryDenominatorShift);
                if (zeroRunK < 0 || zeroRunK > 31)
                {
                    error = $"ALAC zero-run Rice parameter {zeroRunK} is outside the supported range.";
                    return false;
                }

                var zeroRunM = ((1u << zeroRunK) - 1u) & ((1u << limit) - 1u);
                if (!TryReadRiceValue16(ref reader, zeroRunM, zeroRunK, out var zeroRunLength, out error))
                {
                    return false;
                }

                if (zeroRunLength > sampleCount - writeIndex)
                {
                    error = "ALAC zero-run length exceeds remaining sample count.";
                    return false;
                }

                for (var i = 0; i < zeroRunLength; i++)
                {
                    residuals[writeIndex++] = 0;
                }

                signModifier = zeroRunLength < 0xffff ? 1u : 0u;
                history = 0;
            }
        }

        return true;
    }

    private static int[] ApplyPredictor(ReadOnlySpan<int> residuals, int sampleSize, int quantization, ReadOnlySpan<short> coefficients)
    {
        var decoded = new int[residuals.Length];
        if (residuals.Length == 0)
        {
            return decoded;
        }

        decoded[0] = SignExtend(residuals[0], sampleSize);

        if (coefficients.Length == 0)
        {
            for (var i = 1; i < residuals.Length; i++)
            {
                decoded[i] = SignExtend(residuals[i], sampleSize);
            }

            return decoded;
        }

        if (coefficients.Length == 31)
        {
            for (var i = 1; i < residuals.Length; i++)
            {
                decoded[i] = SignExtend(decoded[i - 1] + residuals[i], sampleSize);
            }

            return decoded;
        }

        var primedSamples = Math.Min(coefficients.Length, residuals.Length - 1);
        for (var i = 1; i <= primedSamples; i++)
        {
            decoded[i] = SignExtend(decoded[i - 1] + residuals[i], sampleSize);
        }

        if (primedSamples < coefficients.Length)
        {
            return decoded;
        }

        var adaptiveCoefficients = coefficients.ToArray();
        for (var i = coefficients.Length + 1; i < residuals.Length; i++)
        {
            var previousBase = decoded[i - coefficients.Length - 1];
            var sum = previousBase << quantization;
            for (var j = 0; j < coefficients.Length; j++)
            {
                sum = unchecked(sum + adaptiveCoefficients[j] * (decoded[i - j - 1] - previousBase));
            }

            var predicted = (sum + (1 << (quantization - 1))) >> quantization;
            var residual = residuals[i];
            var sample = SignExtend(predicted + residual, sampleSize);
            decoded[i] = sample;

            AdaptCoefficients(adaptiveCoefficients, decoded, i, previousBase, quantization, residual);
        }

        return decoded;
    }

    private static void AdaptCoefficients(Span<short> coefficients, int[] decoded, int sampleIndex, int previousBase, int quantization, int residual)
    {
        if (residual > 0)
        {
            for (var j = coefficients.Length - 1; j >= 0; j--)
            {
                var difference = previousBase - decoded[sampleIndex - 1 - j];
                var sign = Sign(difference);
                coefficients[j] = unchecked((short)(coefficients[j] - sign));
                residual -= (coefficients.Length - j) * ((sign * difference) >> quantization);
                if (residual <= 0)
                {
                    break;
                }
            }
        }
        else if (residual < 0)
        {
            for (var j = coefficients.Length - 1; j >= 0; j--)
            {
                var difference = previousBase - decoded[sampleIndex - 1 - j];
                var sign = Sign(difference);
                coefficients[j] = unchecked((short)(coefficients[j] + sign));
                residual -= (coefficients.Length - j) * (((-sign) * difference) >> quantization);
                if (residual >= 0)
                {
                    break;
                }
            }
        }
    }

    private static bool TryReadRiceValue32(ref AlacBitReader reader, uint m, int k, int maxBits, out uint value, out string? error)
    {
        value = 0;
        error = null;

        var prefix = 0u;
        var terminated = false;
        for (var i = 0; i < MaxRicePrefix; i++)
        {
            if (!reader.TryReadBits(1, out var bit))
            {
                error = "ALAC Rice code ended before its unary prefix was complete.";
                return false;
            }

            if (bit == 0)
            {
                terminated = true;
                break;
            }

            prefix++;
        }

        if (!terminated)
        {
            if (!reader.TryReadBits(maxBits, out value))
            {
                error = "ALAC Rice escape value ended before its direct sample bits were complete.";
                return false;
            }

            return true;
        }

        value = prefix;
        if (k == 1)
        {
            return true;
        }

        if (k <= 0 || k > 31)
        {
            error = $"ALAC Rice parameter {k} is outside the supported range.";
            return false;
        }

        if (!reader.TryReadBits(k, out var extraBits))
        {
            error = "ALAC Rice code ended before its extra bits were complete.";
            return false;
        }

        value = prefix * m;
        if (extraBits > 1)
        {
            value += extraBits - 1;
        }
        else
        {
            reader.RewindBits(1);
        }

        return true;
    }

    private static bool TryReadRiceValue16(ref AlacBitReader reader, uint m, int k, out uint value, out string? error)
    {
        value = 0;
        error = null;

        if (k <= 0 || k > 31)
        {
            error = $"ALAC zero-run Rice parameter {k} is outside the supported range.";
            return false;
        }

        var prefix = 0u;
        var terminated = false;
        for (var i = 0; i < MaxRicePrefix; i++)
        {
            if (!reader.TryReadBits(1, out var bit))
            {
                error = "ALAC zero-run Rice code ended before its unary prefix was complete.";
                return false;
            }

            if (bit == 0)
            {
                terminated = true;
                break;
            }

            prefix++;
        }

        if (!terminated)
        {
            if (!reader.TryReadBits(MaxZeroRunBits, out value))
            {
                error = "ALAC zero-run Rice escape ended before its direct run bits were complete.";
                return false;
            }

            return true;
        }

        if (!reader.TryReadBits(k, out var extraBits))
        {
            error = "ALAC zero-run Rice code ended before its extra bits were complete.";
            return false;
        }

        value = prefix * m;
        if (extraBits > 1)
        {
            value += extraBits - 1;
        }
        else
        {
            reader.RewindBits(1);
        }

        return true;
    }

    private static void DecorrelateStereo(int[] leftOrMid, int[] rightOrSide, int interlacingShift, int interlacingLeftWeight)
    {
        for (var i = 0; i < leftOrMid.Length; i++)
        {
            var mid = leftOrMid[i];
            var side = rightOrSide[i];
            var right = mid - ((side * interlacingLeftWeight) >> interlacingShift);
            var left = right + side;
            leftOrMid[i] = left;
            rightOrSide[i] = right;
        }
    }

    private static AlacPcmBuffer CreatePcmBuffer(int[][] channels, AlacFrameMetadata metadata)
    {
        const int bytesPerSample = SupportedSampleSize / 8;

        var pcm = new byte[checked(metadata.SampleCount * metadata.ChannelCount * bytesPerSample)];
        var offset = 0;
        for (var sample = 0; sample < metadata.SampleCount; sample++)
        {
            for (var channel = 0; channel < metadata.ChannelCount; channel++)
            {
                BinaryPrimitives.WriteInt16LittleEndian(pcm.AsSpan(offset, bytesPerSample), checked((short)channels[channel][sample]));
                offset += bytesPerSample;
            }
        }

        return new AlacPcmBuffer(
            pcm,
            SupportedSampleSize,
            bytesPerSample,
            metadata.SampleCount,
            metadata.ChannelCount,
            IsInterleaved: true,
            IsLittleEndian: true,
            CalculateStatistics(channels));
    }

    private static IReadOnlyList<AlacPcmChannelStatistics> CalculateStatistics(int[][] channels)
    {
        var statistics = new AlacPcmChannelStatistics[channels.Length];
        for (var channel = 0; channel < channels.Length; channel++)
        {
            var samples = channels[channel];
            if (samples.Length == 0)
            {
                statistics[channel] = new AlacPcmChannelStatistics(channel, 0, 0, 0, 0, 0, 0, 0);
                continue;
            }

            var minimum = int.MaxValue;
            var maximum = int.MinValue;
            var peak = 0;
            var zeroCount = 0;
            long sum = 0;

            foreach (var sample in samples)
            {
                minimum = Math.Min(minimum, sample);
                maximum = Math.Max(maximum, sample);
                peak = Math.Max(peak, sample == int.MinValue ? int.MaxValue : Math.Abs(sample));
                if (sample == 0)
                {
                    zeroCount++;
                }

                sum += sample;
            }

            statistics[channel] = new AlacPcmChannelStatistics(
                channel,
                minimum,
                maximum,
                peak,
                (double)sum / samples.Length,
                zeroCount,
                samples[0],
                samples[^1]);
        }

        return statistics;
    }

    private static int[][] CreateChannelBuffers(int channelCount, int sampleCount)
    {
        var channels = new int[channelCount][];
        for (var channel = 0; channel < channelCount; channel++)
        {
            channels[channel] = new int[sampleCount];
        }

        return channels;
    }

    private static int DecodeSignedResidual(uint value)
    {
        return (value & 1) == 0
            ? checked((int)(value >> 1))
            : -checked((int)((value + 1) >> 1));
    }

    private static int SignExtend(int value, int bits)
    {
        if (bits <= 0 || bits >= 32)
        {
            return value;
        }

        var shift = 32 - bits;
        return (value << shift) >> shift;
    }

    private static int LeadingZeroCount(uint value)
    {
        return value == 0 ? 32 : BitOperations.LeadingZeroCount(value);
    }

    private static int Sign(int value)
    {
        return value > 0 ? 1 : value < 0 ? -1 : 0;
    }

    private static int Log2(uint value)
    {
        return value == 0 ? 0 : BitOperations.Log2(value);
    }

    private sealed record CompressedFrameHeader(
        int InterlacingShift,
        int InterlacingLeftWeight,
        ChannelPredictionHeader[] ChannelHeaders);

    private sealed record ChannelPredictionHeader(
        int PredictionType,
        int PredictionQuantization,
        int RiceModifier,
        int PredictorCoefficientCount,
        short[] Coefficients);
}
