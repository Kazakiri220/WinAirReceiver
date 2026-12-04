// SPDX-License-Identifier: GPL-3.0-or-later

using System.Buffers.Binary;
using WinAirReceiver.Audio;

namespace WinAirReceiver.Core.Tests;

internal static class PcmAudioSourceSmokeTests
{
    public static bool FillsGapsAndTrimsOverlapsByDeviceFramePosition()
    {
        var format = new PcmAudioFormat(48_000, 2, PcmSampleFormat.SignedInt16);
        var filler = new PcmFrameGapFiller(format);
        var first = CreateInt16Frame(format, framePosition: 0, frameCount: 5, sample: 100);
        var afterGap = CreateInt16Frame(format, framePosition: 8, frameCount: 3, sample: 200);
        var overlap = CreateInt16Frame(format, framePosition: 9, frameCount: 4, sample: 300);

        var firstOutput = filler.Fill(first);
        var gapOutput = filler.Fill(afterGap);
        var overlapOutput = filler.Fill(overlap);

        return firstOutput.Count == 1
            && ReferenceEquals(firstOutput[0], first)
            && gapOutput.Count == 2
            && gapOutput[0].IsSilence
            && gapOutput[0].FramePosition == 5
            && gapOutput[0].FrameCount == 3
            && gapOutput[0].InterleavedBytes.All(static value => value == 0)
            && ReferenceEquals(gapOutput[1], afterGap)
            && overlapOutput.Count == 1
            && overlapOutput[0].FramePosition == 11
            && overlapOutput[0].FrameCount == 2
            && ReadInt16(overlapOutput[0].InterleavedBytes, 0) == 300;
    }

    public static bool ResamplesStereoFloatWithoutClippingAndPreservesFrequency()
    {
        const int sourceRate = 48_000;
        const int durationFrames = 4_800;
        const double frequency = 1_000;
        var inputFormat = new PcmAudioFormat(sourceRate, 2, PcmSampleFormat.IeeeFloat32);
        var source = new byte[durationFrames * inputFormat.BlockAlign];
        for (var frame = 0; frame < durationFrames; frame++)
        {
            var sample = (float)(0.9 * Math.Sin(2.0 * Math.PI * frequency * frame / sourceRate));
            WriteFloat(source, frame * inputFormat.BlockAlign, sample);
            WriteFloat(source, (frame * inputFormat.BlockAlign) + sizeof(float), sample);
        }

        var resampler = new PcmToRaopResampler(inputFormat);
        var first = resampler.Process(new PcmAudioFrame(inputFormat, source, durationFrames, 0, isSilence: false));
        var tail = resampler.Flush();
        var output = Combine(first, tail);
        var leftSamples = Enumerable.Range(0, output.FrameCount)
            .Select(index => ReadInt16(output.InterleavedBytes, index * output.Format.BlockAlign))
            .ToArray();
        var zeroCrossings = 0;
        for (var index = 101; index < leftSamples.Length - 100; index++)
        {
            if ((leftSamples[index - 1] < 0 && leftSamples[index] >= 0)
                || (leftSamples[index - 1] >= 0 && leftSamples[index] < 0))
            {
                zeroCrossings++;
            }
        }

        return output.Format == new PcmAudioFormat(44_100, 2, PcmSampleFormat.SignedInt16)
            && output.FrameCount == 4_410
            && leftSamples.All(static sample => Math.Abs((int)sample) <= 30_000)
            && zeroCrossings is >= 185 and <= 205;
    }

    public static bool PreservesContinuousSilenceThroughResampleAndFlush()
    {
        var inputFormat = new PcmAudioFormat(48_000, 2, PcmSampleFormat.IeeeFloat32);
        var source = new byte[480 * inputFormat.BlockAlign];
        var resampler = new PcmToRaopResampler(inputFormat);
        var first = resampler.Process(new PcmAudioFrame(inputFormat, source, 480, 0, isSilence: true));
        var tail = resampler.Flush();
        var output = Combine(first, tail);

        return output.FrameCount == 441
            && output.IsSilence
            && output.InterleavedBytes.All(static value => value == 0);
    }

    private static PcmAudioFrame CreateInt16Frame(PcmAudioFormat format, long framePosition, int frameCount, short sample)
    {
        var bytes = new byte[frameCount * format.BlockAlign];
        for (var frame = 0; frame < frameCount; frame++)
        {
            for (var channel = 0; channel < format.Channels; channel++)
            {
                BinaryPrimitives.WriteInt16LittleEndian(bytes.AsSpan((frame * format.BlockAlign) + (channel * sizeof(short)), sizeof(short)), sample);
            }
        }

        return new PcmAudioFrame(format, bytes, frameCount, framePosition, isSilence: sample == 0);
    }

    private static void WriteFloat(byte[] bytes, int offset, float value)
    {
        BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(offset, sizeof(float)), BitConverter.SingleToInt32Bits(value));
    }

    private static short ReadInt16(byte[] bytes, int offset)
    {
        return BinaryPrimitives.ReadInt16LittleEndian(bytes.AsSpan(offset, sizeof(short)));
    }

    private static PcmAudioFrame Combine(PcmAudioFrame? first, PcmAudioFrame? tail)
    {
        var frames = new[] { first, tail }.Where(static frame => frame is not null).Cast<PcmAudioFrame>().ToArray();
        if (frames.Length == 0)
        {
            throw new InvalidOperationException("Resampler did not produce any output.");
        }

        var format = frames[0].Format;
        var bytes = frames.SelectMany(static frame => frame.InterleavedBytes).ToArray();
        var frameCount = frames.Sum(static frame => frame.FrameCount);
        return new PcmAudioFrame(format, bytes, frameCount, frames[0].FramePosition, frames.All(static frame => frame.IsSilence));
    }
}
