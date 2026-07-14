// SPDX-License-Identifier: GPL-3.0-or-later

using System.Buffers.Binary;
using WinAirReceiver.Raop;

namespace WinAirReceiver.Sender;

public static class RaopAlacFrameEncoder
{
    public static byte[] EncodeUncompressed(RaopAudioFormat format, ReadOnlySpan<byte> interleavedPcm, int frameCount)
    {
        ArgumentNullException.ThrowIfNull(format);
        if (format.SampleSize != 16 || format.Channels is not (1 or 2))
        {
            throw new ArgumentException("RAOP uncompressed ALAC encoding requires 16-bit mono or stereo format.", nameof(format));
        }

        if (frameCount is < 1 or > RaopAudioFormat.MaxSamplesPerFrame || frameCount > format.SamplesPerFrame)
        {
            throw new ArgumentOutOfRangeException(nameof(frameCount), "PCM frame count must fit the negotiated RAOP packet size.");
        }

        var expectedBytes = checked(frameCount * format.Channels * sizeof(short));
        if (interleavedPcm.Length != expectedBytes)
        {
            throw new ArgumentException("PCM byte length does not match the frame count and RAOP format.", nameof(interleavedPcm));
        }

        var writer = new AlacBitWriter();
        writer.WriteBits(format.Channels == 1 ? 0U : 1U, 3);
        writer.WriteBits(0, 4); // element instance tag
        writer.WriteBits(0, 12); // reserved
        writer.WriteBit(true); // explicit sample count allows a final partial packet
        writer.WriteBits(0, 2); // shifted bytes
        writer.WriteBit(true); // uncompressed ALAC escape frame
        writer.WriteBits(checked((uint)frameCount), 32);

        for (var frame = 0; frame < frameCount; frame++)
        {
            var frameOffset = checked(frame * format.Channels * sizeof(short));
            for (var channel = 0; channel < format.Channels; channel++)
            {
                var sample = BinaryPrimitives.ReadInt16LittleEndian(interleavedPcm.Slice(frameOffset + (channel * sizeof(short)), sizeof(short)));
                writer.WriteBits(unchecked((ushort)sample), 16);
            }
        }

        return writer.ToArray();
    }

    private sealed class AlacBitWriter
    {
        private readonly List<byte> bytes = [];
        private int bitCount;

        public void WriteBit(bool value)
        {
            var byteIndex = bitCount / 8;
            if (byteIndex == bytes.Count)
            {
                bytes.Add(0);
            }

            if (value)
            {
                bytes[byteIndex] |= (byte)(1 << (7 - (bitCount % 8)));
            }

            bitCount++;
        }

        public void WriteBits(uint value, int count)
        {
            if (count is < 0 or > 32)
            {
                throw new ArgumentOutOfRangeException(nameof(count));
            }

            for (var bit = count - 1; bit >= 0; bit--)
            {
                WriteBit(((value >> bit) & 1) != 0);
            }
        }

        public byte[] ToArray() => bytes.ToArray();
    }
}
