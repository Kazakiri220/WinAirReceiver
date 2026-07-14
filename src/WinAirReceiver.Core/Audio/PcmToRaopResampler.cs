// SPDX-License-Identifier: GPL-3.0-or-later

using System.Buffers.Binary;

namespace WinAirReceiver.Audio;

public sealed class PcmToRaopResampler
{
    private const int OutputSampleRate = 44_100;
    private const int OutputChannels = 2;
    private const int HalfTapCount = 16;
    private const int TapCount = HalfTapCount * 2;

    private readonly PcmAudioFormat inputFormat;
    private readonly PcmAudioFormat outputFormat = new(OutputSampleRate, OutputChannels, PcmSampleFormat.SignedInt16);
    private readonly List<float> leftSamples = [];
    private readonly List<float> rightSamples = [];
    private bool initialized;
    private bool flushed;
    private long inputStartPosition;
    private long bufferedStartPosition;
    private long inputEndPosition;
    private long inputFrameCount;
    private long outputFramePosition;
    private long outputFramesEmitted;
    private double nextInputPosition;
    private uint ditherState = 0x9e3779b9;

    public PcmToRaopResampler(PcmAudioFormat inputFormat)
    {
        this.inputFormat = inputFormat ?? throw new ArgumentNullException(nameof(inputFormat));
    }

    public PcmAudioFormat InputFormat => inputFormat;

    public PcmAudioFormat OutputFormat => outputFormat;

    public PcmAudioFrame? Process(PcmAudioFrame frame)
    {
        ArgumentNullException.ThrowIfNull(frame);
        if (flushed)
        {
            throw new InvalidOperationException("The resampler cannot process frames after it has been flushed.");
        }

        if (frame.Format != inputFormat)
        {
            throw new ArgumentException("PCM frame format does not match the resampler input format.", nameof(frame));
        }

        InitializeOrValidatePosition(frame);
        Append(frame);
        return CreateOutputFrame(includeTail: false);
    }

    public PcmAudioFrame? Flush()
    {
        if (flushed)
        {
            return null;
        }

        flushed = true;
        return initialized ? CreateOutputFrame(includeTail: true) : null;
    }

    private void InitializeOrValidatePosition(PcmAudioFrame frame)
    {
        if (!initialized)
        {
            initialized = true;
            inputStartPosition = frame.FramePosition;
            bufferedStartPosition = frame.FramePosition;
            inputEndPosition = frame.FramePosition;
            nextInputPosition = frame.FramePosition;
            outputFramePosition = RoundFrameCount(frame.FramePosition, OutputSampleRate, inputFormat.SampleRate);
            return;
        }

        if (frame.FramePosition != inputEndPosition)
        {
            throw new ArgumentException("PCM frames must be continuous. Fill device-position gaps before resampling.", nameof(frame));
        }
    }

    private void Append(PcmAudioFrame frame)
    {
        var bytes = frame.InterleavedBytes.AsSpan();
        for (var frameIndex = 0; frameIndex < frame.FrameCount; frameIndex++)
        {
            var offset = checked(frameIndex * inputFormat.BlockAlign);
            leftSamples.Add(ReadSample(bytes, offset));
            rightSamples.Add(inputFormat.Channels == 1
                ? leftSamples[^1]
                : ReadSample(bytes, checked(offset + inputFormat.BytesPerSample)));
        }

        inputEndPosition = checked(inputEndPosition + frame.FrameCount);
        inputFrameCount = checked(inputFrameCount + frame.FrameCount);
    }

    private float ReadSample(ReadOnlySpan<byte> bytes, int offset)
    {
        return inputFormat.SampleFormat switch
        {
            PcmSampleFormat.IeeeFloat32 => Math.Clamp(
                BitConverter.Int32BitsToSingle(BinaryPrimitives.ReadInt32LittleEndian(bytes.Slice(offset, sizeof(float)))),
                -1.0f,
                1.0f),
            PcmSampleFormat.SignedInt16 => BinaryPrimitives.ReadInt16LittleEndian(bytes.Slice(offset, sizeof(short))) / 32768.0f,
            _ => throw new InvalidOperationException("Unsupported PCM sample format.")
        };
    }

    private PcmAudioFrame? CreateOutputFrame(bool includeTail)
    {
        var output = new List<float>();
        var targetFrameCount = includeTail
            ? RoundFrameCount(inputFrameCount, OutputSampleRate, inputFormat.SampleRate)
            : long.MaxValue;
        while (outputFramesEmitted < targetFrameCount
            && (includeTail || nextInputPosition + HalfTapCount <= inputEndPosition))
        {
            output.Add(Resample(leftSamples));
            output.Add(Resample(rightSamples));
            outputFramesEmitted++;
            nextInputPosition += (double)inputFormat.SampleRate / OutputSampleRate;
        }

        DiscardConsumedInput();
        if (output.Count == 0)
        {
            return null;
        }

        var frameCount = output.Count / OutputChannels;
        var bytes = new byte[checked(frameCount * outputFormat.BlockAlign)];
        for (var index = 0; index < output.Count; index++)
        {
            BinaryPrimitives.WriteInt16LittleEndian(bytes.AsSpan(index * sizeof(short), sizeof(short)), FloatToInt16(output[index]));
        }

        var frame = new PcmAudioFrame(outputFormat, bytes, frameCount, outputFramePosition, IsSilence(output));
        outputFramePosition = checked(outputFramePosition + frameCount);
        return frame;
    }

    private float Resample(List<float> samples)
    {
        var center = (long)Math.Floor(nextInputPosition);
        var fractionalOffset = nextInputPosition - center;
        var cutoff = Math.Min(1.0, (double)OutputSampleRate / inputFormat.SampleRate) * 0.94;
        double sum = 0;
        double weightSum = 0;
        for (var tap = -HalfTapCount + 1; tap <= HalfTapCount; tap++)
        {
            var sampleOffset = tap - fractionalOffset;
            var absoluteOffset = Math.Abs(sampleOffset);
            if (absoluteOffset >= HalfTapCount)
            {
                continue;
            }

            var normalizedOffset = Math.PI * sampleOffset * cutoff;
            var sinc = Math.Abs(normalizedOffset) < double.Epsilon ? 1.0 : Math.Sin(normalizedOffset) / normalizedOffset;
            var window = 0.42
                + (0.5 * Math.Cos(Math.PI * sampleOffset / HalfTapCount))
                + (0.08 * Math.Cos(2.0 * Math.PI * sampleOffset / HalfTapCount));
            var weight = cutoff * sinc * window;
            sum += GetSample(samples, checked(center + tap)) * weight;
            weightSum += weight;
        }

        return weightSum == 0 ? 0 : (float)Math.Clamp(sum / weightSum, -1.0, 1.0);
    }

    private float GetSample(List<float> samples, long position)
    {
        var offset = position - bufferedStartPosition;
        return offset is < 0 or > int.MaxValue || offset >= samples.Count ? 0 : samples[(int)offset];
    }

    private void DiscardConsumedInput()
    {
        var keepFrom = (long)Math.Floor(nextInputPosition) - HalfTapCount;
        var discardCount = checked((int)Math.Clamp(keepFrom - bufferedStartPosition, 0, leftSamples.Count));
        if (discardCount == 0)
        {
            return;
        }

        leftSamples.RemoveRange(0, discardCount);
        rightSamples.RemoveRange(0, discardCount);
        bufferedStartPosition += discardCount;
    }

    private short FloatToInt16(float sample)
    {
        if (sample == 0)
        {
            return 0;
        }

        var dither = NextDither() - NextDither();
        var scaled = (int)Math.Round((Math.Clamp(sample, -1.0f, 1.0f) * short.MaxValue) + dither, MidpointRounding.AwayFromZero);
        return checked((short)Math.Clamp(scaled, short.MinValue, short.MaxValue));
    }

    private double NextDither()
    {
        ditherState ^= ditherState << 13;
        ditherState ^= ditherState >> 17;
        ditherState ^= ditherState << 5;
        return (ditherState / (double)uint.MaxValue) - 0.5;
    }

    private static long RoundFrameCount(long frameCount, int outputRate, int inputRate)
    {
        return checked(((frameCount * outputRate) + (inputRate / 2L)) / inputRate);
    }

    private static bool IsSilence(IReadOnlyList<float> samples)
    {
        return samples.All(static sample => sample == 0);
    }
}
