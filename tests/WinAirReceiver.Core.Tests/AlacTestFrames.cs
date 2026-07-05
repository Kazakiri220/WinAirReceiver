// SPDX-License-Identifier: GPL-3.0-or-later

using System.Buffers.Binary;
using WinAirReceiver.Raop;
using WinAirReceiver.Sdp;

namespace WinAirReceiver.Core.Tests;

internal static class AlacTestFrames
{
    public static RaopAudioFormat CreateFormat(int sampleCount, int channels = 2)
    {
        var fmtp = RaopFmtp.Parse($"96 {sampleCount} 0 16 40 10 14 {channels} 255 0 0 44100");
        if (!RaopAudioFormat.TryCreate(fmtp, out var format, out _) || format is null)
        {
            throw new InvalidOperationException("Test ALAC format could not be created.");
        }

        return format;
    }

    public static byte[] CreateUncompressedMonoFrame(params short[] samples)
    {
        var writer = new BitWriter();
        WriteElementHeader(writer, elementType: 0, samples.Length, notCompressed: true);
        foreach (var sample in samples)
        {
            writer.WriteBits(unchecked((ushort)sample), 16);
        }

        return writer.ToArray();
    }

    public static byte[] CreateUncompressedStereoFrame(params (short Left, short Right)[] samples)
    {
        var writer = new BitWriter();
        WriteElementHeader(writer, elementType: 1, samples.Length, notCompressed: true);
        foreach (var (left, right) in samples)
        {
            writer.WriteBits(unchecked((ushort)left), 16);
            writer.WriteBits(unchecked((ushort)right), 16);
        }

        return writer.ToArray();
    }

    public static byte[] CreateCompressedMonoZeroFrame(int sampleCount)
    {
        var writer = new BitWriter();
        WriteElementHeader(writer, elementType: 0, sampleCount, notCompressed: false);
        WriteCompressedZeroCoefficientHeaders(writer, channelCount: 1);
        WriteZeroThenRun(writer, sampleCount - 1);
        return writer.ToArray();
    }

    public static byte[] CreateCompressedStereoZeroFrame(int sampleCount)
    {
        var writer = new BitWriter();
        WriteElementHeader(writer, elementType: 1, sampleCount, notCompressed: false);
        WriteCompressedZeroCoefficientHeaders(writer, channelCount: 2);

        for (var channel = 0; channel < 2; channel++)
        {
            WriteZeroThenRun(writer, sampleCount - 1);
        }

        return writer.ToArray();
    }

    public static byte[] CreateCompressedStereoSimpleFrame()
    {
        var writer = new BitWriter();
        WriteElementHeader(writer, elementType: 1, sampleCount: 4, notCompressed: false);
        WriteCompressedZeroCoefficientHeaders(writer, channelCount: 2);

        writer.WriteBits(0b11110, 5); // channel 0: residual +2, then three zeros
        writer.WriteBit(false);
        writer.WriteBit(false);
        writer.WriteBit(false);

        writer.WriteBits(0b1110, 4); // channel 1: residual -2, one zero, then a zero-run of two
        writer.WriteBit(false);
        writer.WriteBit(false);
        writer.WriteBits(0b011, 3);

        return writer.ToArray();
    }

    public static byte[] CreateCompressedStereoDecorrelatedSingleSampleFrame()
    {
        var writer = new BitWriter();
        WriteElementHeader(writer, elementType: 1, sampleCount: 1, notCompressed: false);

        writer.WriteBits(1, 8); // interlacing shift
        writer.WriteBits(1, 8); // interlacing left weight
        for (var channel = 0; channel < 2; channel++)
        {
            writer.WriteBits(0, 4); // prediction type
            writer.WriteBits(4, 4); // prediction quantization
            writer.WriteBits(4, 3); // Rice modifier
            writer.WriteBits(0, 5); // predictor coefficient count
        }

        WriteUnaryRiceValueForK1(writer, 6); // mid residual +3
        WriteUnaryRiceValueForK1(writer, 4); // side residual +2

        return writer.ToArray();
    }

    public static byte[] CreateCompressedMonoK2ExtraBitsFrame()
    {
        var writer = new BitWriter();
        WriteElementHeader(writer, elementType: 0, sampleCount: 2, notCompressed: false);
        WriteCompressedZeroCoefficientHeaders(writer, channelCount: 1);

        writer.WriteBits(0b1011, 4); // value 5 => residual -3 when k=2.
        writer.WriteBits(0b011, 3); // value 2 => residual +1 when k=2.

        return writer.ToArray();
    }

    public static byte[] CreateExpectedPcm(params short[] samples)
    {
        var pcm = new byte[samples.Length * sizeof(short)];
        var offset = 0;
        foreach (var sample in samples)
        {
            BinaryPrimitives.WriteInt16LittleEndian(pcm.AsSpan(offset, sizeof(short)), sample);
            offset += sizeof(short);
        }

        return pcm;
    }

    public static byte[] CreateExpectedPcm(params (short Left, short Right)[] samples)
    {
        var pcm = new byte[samples.Length * 2 * sizeof(short)];
        var offset = 0;
        foreach (var (left, right) in samples)
        {
            BinaryPrimitives.WriteInt16LittleEndian(pcm.AsSpan(offset, sizeof(short)), left);
            offset += sizeof(short);
            BinaryPrimitives.WriteInt16LittleEndian(pcm.AsSpan(offset, sizeof(short)), right);
            offset += sizeof(short);
        }

        return pcm;
    }

    private static void WriteElementHeader(BitWriter writer, int elementType, int sampleCount, bool notCompressed)
    {
        writer.WriteBits(unchecked((uint)elementType), 3);
        writer.WriteBits(0, 4); // element instance tag
        writer.WriteBits(0, 12); // reserved
        writer.WriteBit(true); // explicit sample count follows
        writer.WriteBits(0, 2); // shifted byte count
        writer.WriteBit(notCompressed);
        writer.WriteBits(unchecked((uint)sampleCount), 32);
    }

    private static void WriteCompressedZeroCoefficientHeaders(BitWriter writer, int channelCount)
    {
        writer.WriteBits(0, 8); // interlacing shift
        writer.WriteBits(0, 8); // interlacing left weight
        for (var channel = 0; channel < channelCount; channel++)
        {
            writer.WriteBits(0, 4); // prediction type
            writer.WriteBits(4, 4); // prediction quantization
            writer.WriteBits(4, 3); // Rice modifier
            writer.WriteBits(0, 5); // predictor coefficient count
        }
    }

    private static void WriteZeroThenRun(BitWriter writer, int runLength)
    {
        writer.WriteBit(false); // first zero residual
        writer.WriteBit(false); // zero-run prefix
        writer.WriteBits(unchecked((uint)(runLength + 1)), 4);
    }

    private static void WriteUnaryRiceValueForK1(BitWriter writer, int value)
    {
        if (value is < 0 or >= 9)
        {
            throw new ArgumentOutOfRangeException(nameof(value), "Test helper only writes non-escape k=1 Rice values.");
        }

        for (var i = 0; i < value; i++)
        {
            writer.WriteBit(true);
        }

        writer.WriteBit(false);
    }

    private sealed class BitWriter
    {
        private readonly List<byte> bytes = [];
        private int bitOffset;

        public void WriteBit(bool value)
        {
            var byteIndex = bitOffset / 8;
            if (byteIndex == bytes.Count)
            {
                bytes.Add(0);
            }

            if (value)
            {
                bytes[byteIndex] = (byte)(bytes[byteIndex] | (1 << (7 - (bitOffset % 8))));
            }

            bitOffset++;
        }

        public void WriteBits(uint value, int count)
        {
            for (var i = count - 1; i >= 0; i--)
            {
                WriteBit(((value >> i) & 0x01) != 0);
            }
        }

        public byte[] ToArray() => bytes.ToArray();
    }
}
