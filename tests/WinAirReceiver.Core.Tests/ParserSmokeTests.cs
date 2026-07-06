// SPDX-License-Identifier: GPL-3.0-or-later

using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;
using WinAirReceiver.Alac;
using WinAirReceiver.Playback;
using WinAirReceiver.Raop;
using WinAirReceiver.Rtsp;
using WinAirReceiver.Sdp;
using WinAirReceiver.Rtp;

namespace WinAirReceiver.Core.Tests;

public static class ParserSmokeTests
{
    public static bool ParsesRtspRequest()
    {
        var request = RtspRequestParser.Parse("OPTIONS * RTSP/1.0\r\nCSeq: 1\r\nUser-Agent: AirPlay\r\n\r\n");

        return request.Method == "OPTIONS"
            && request.RequestUri == "*"
            && request.Protocol == "RTSP/1.0"
            && request.GetHeader("cseq") == "1";
    }

    public static bool PreservesRtspRequestBodyBytes()
    {
        byte[] body = [0xff, 0x00, 0x80, 0x41];
        var header = Encoding.ASCII.GetBytes(
            "SET_PARAMETER rtsp://127.0.0.1/stream RTSP/1.0\r\n"
            + "CSeq: 2\r\n"
            + "Content-Type: image/jpeg\r\n"
            + "Content-Length: 4\r\n\r\n");
        var requestBytes = new byte[header.Length + body.Length];
        header.CopyTo(requestBytes, 0);
        body.CopyTo(requestBytes, header.Length);

        var request = RtspRequestParser.Parse(requestBytes);
        return request.Method == "SET_PARAMETER"
            && request.GetHeader("Content-Type") == "image/jpeg"
            && request.BodyBytes.SequenceEqual(body);
    }

    public static bool ParsesSdpAttributes()
    {
        var session = SdpParser.Parse("v=0\r\na=fmtp:96 352 0 16 40 10 14 2 255 0 0 44100\r\na=aesiv:abc\r\n");
        var fmtp = RaopFmtp.Parse(session.GetAttribute("fmtp") ?? string.Empty);

        return session.GetAttribute("aesiv") == "abc"
            && fmtp.SamplesPerFrame == 352
            && fmtp.SampleSize == 16
            && fmtp.SampleRate == 44100;
    }

    public static bool ParsesRtpHeader()
    {
        Span<byte> packet = stackalloc byte[12]
        {
            0x80, 0x60, 0x12, 0x34,
            0x01, 0x02, 0x03, 0x04,
            0x05, 0x06, 0x07, 0x08
        };

        return RtpPacketHeader.TryParse(packet, out var header)
            && header.Version == 2
            && header.PayloadType == 0x60
            && header.SequenceNumber == 0x1234
            && header.Timestamp == 0x01020304
            && header.Ssrc == 0x05060708;
    }

    public static bool ExtractsRtpPayloadRange()
    {
        Span<byte> packet = stackalloc byte[25]
        {
            0xb0, 0x60, 0x12, 0x34,
            0x01, 0x02, 0x03, 0x04,
            0x05, 0x06, 0x07, 0x08,
            0xab, 0xcd, 0x00, 0x01,
            0x10, 0x20, 0x30, 0x40,
            0xaa, 0xbb, 0xcc,
            0x00, 0x02
        };

        return RtpPacketHeader.TryGetPayloadRange(packet, out var header, out var payloadOffset, out var payloadLength)
            && header.Padding
            && header.Extension
            && payloadOffset == 20
            && payloadLength == 3;
    }

    public static bool ParsesDmapTaggedMetadata()
    {
        var payload = DmapContainer(
            "mlit",
            DmapText("minm", "Track Title"),
            DmapText("asar", "Track Artist"),
            DmapText("asal", "Track Album"));

        return DmapTaggedMetadataParser.TryParse(payload, out var metadata, out var tagCount, out var error)
            && error is null
            && tagCount == 4
            && metadata.Title == "Track Title"
            && metadata.Artist == "Track Artist"
            && metadata.Album == "Track Album";
    }

    public static bool RejectsMalformedDmapTaggedMetadata()
    {
        byte[] payload =
        [
            0x6d, 0x69, 0x6e, 0x6d,
            0x00, 0x00, 0x00, 0x08,
            0x41
        ];

        return !DmapTaggedMetadataParser.TryParse(payload, out _, out _, out var error)
            && error is not null
            && error.Contains("length exceeds", StringComparison.Ordinal);
    }

    public static bool DecryptsRaopAesBlocksAndPreservesTrailingBytes()
    {
        var key = Hex("2b7e151628aed2a6abf7158809cf4f3c");
        var iv = Hex("000102030405060708090a0b0c0d0e0f");
        var encrypted = Hex("7649abac8119b246cee98e9b12e9197d010203");
        var expectedPlainBlock = Hex("6bc1bee22e409f96e93d7e117393172a");

        var decryptor = new RaopAesCbcAudioDecryptor(key, iv);
        var decrypted = decryptor.Decrypt(encrypted);

        return decrypted.EncryptedBlockBytes == 16
            && decrypted.TrailingPlainBytes == 3
            && decrypted.Frame.AsSpan(0, 16).SequenceEqual(expectedPlainBlock)
            && decrypted.Frame.AsSpan(16).SequenceEqual(encrypted.AsSpan(16));
    }

    public static bool DecryptsRaopAesSessionKeyFromBcryptPrivateBlob()
    {
        using var rsa = RSA.Create(2048);
        var parameters = rsa.ExportParameters(true);
        var keyBlob = CreateBcryptRsaFullPrivateBlob(parameters);
        var sessionKey = Hex("00112233445566778899aabbccddeeff");
        var encrypted = rsa.Encrypt(sessionKey, RSAEncryptionPadding.OaepSHA1);

        using var decryptor = new BcryptRaopAesKeyDecryptor(keyBlob);
        var decrypted = decryptor.DecryptAesKey(encrypted);

        return decrypted.SequenceEqual(sessionKey);
    }

    public static bool ParsesAlacFrameHeaderMetadata()
    {
        var fmtp = RaopFmtp.Parse("96 352 0 16 40 10 14 2 255 0 0 44100");
        if (!RaopAudioFormat.TryCreate(fmtp, out var format, out _) || format is null)
        {
            return false;
        }

        var bits = "001"
            + "0000"
            + "000000000000"
            + "1"
            + "00"
            + "1"
            + Convert.ToString(100, 2).PadLeft(32, '0');

        var frame = BitsToBytes(bits);
        return AlacFrameHeaderParser.TryParse(frame, format, out var metadata, out _)
            && metadata is not null
            && metadata.ElementType == AlacChannelElementType.ChannelPair
            && metadata.ChannelCount == 2
            && metadata.SampleCount == 100
            && metadata.IsPartialFrame
            && !metadata.IsCompressed
            && metadata.ExpectedPcmBytes == 400;
    }

    public static bool DecodesUncompressedAlacFrameToPcm()
    {
        var samples = new (short Left, short Right)[]
        {
            (-32768, 0),
            (1234, -1234),
            (32767, -1)
        };
        var format = AlacTestFrames.CreateFormat(samples.Length);
        var frame = AlacTestFrames.CreateUncompressedStereoFrame(samples);
        var expectedPcm = AlacTestFrames.CreateExpectedPcm(samples);

        return AlacFrameDecoder.TryDecode(frame, format, out var decoded, out _)
            && decoded is not null
            && decoded.Metadata.SampleCount == samples.Length
            && decoded.Pcm.SampleCount == samples.Length
            && decoded.Pcm.ChannelCount == 2
            && decoded.Pcm.BitsPerSample == 16
            && decoded.Pcm.InterleavedLittleEndianBytes.SequenceEqual(expectedPcm)
            && decoded.Pcm.ChannelStatistics[0].MinimumSample == -32768
            && decoded.Pcm.ChannelStatistics[0].MaximumSample == 32767
            && decoded.Pcm.ChannelStatistics[0].PeakAbsoluteSample == 32768
            && decoded.Pcm.ChannelStatistics[1].ZeroSampleCount == 1;
    }

    public static bool DecodesUncompressedMonoAlacFrameToPcm()
    {
        short[] samples = [-12, 0, 34];
        var format = AlacTestFrames.CreateFormat(samples.Length, channels: 1);
        var frame = AlacTestFrames.CreateUncompressedMonoFrame(samples);
        var expectedPcm = AlacTestFrames.CreateExpectedPcm(samples);

        return AlacFrameDecoder.TryDecode(frame, format, out var decoded, out _)
            && decoded is not null
            && decoded.Metadata.ElementType == AlacChannelElementType.SingleChannel
            && decoded.Pcm.ChannelCount == 1
            && decoded.Pcm.InterleavedLittleEndianBytes.SequenceEqual(expectedPcm)
            && decoded.Pcm.ChannelStatistics[0].MinimumSample == -12
            && decoded.Pcm.ChannelStatistics[0].MaximumSample == 34
            && decoded.Pcm.ChannelStatistics[0].ZeroSampleCount == 1;
    }

    public static bool DecodesCompressedAlacZeroFrameToPcm()
    {
        var format = AlacTestFrames.CreateFormat(4);
        var frame = AlacTestFrames.CreateCompressedStereoZeroFrame(4);

        return AlacFrameDecoder.TryDecode(frame, format, out var decoded, out _)
            && decoded is not null
            && decoded.Metadata.IsCompressed
            && decoded.Pcm.InterleavedLittleEndianBytes.Length == 16
            && decoded.Pcm.InterleavedLittleEndianBytes.All(static b => b == 0)
            && decoded.Pcm.ChannelStatistics.Count == 2
            && decoded.Pcm.ChannelStatistics.All(static s => s.ZeroSampleCount == 4);
    }

    public static bool DecodesCompressedMonoAlacZeroFrameToPcm()
    {
        var format = AlacTestFrames.CreateFormat(4, channels: 1);
        var frame = AlacTestFrames.CreateCompressedMonoZeroFrame(4);

        return AlacFrameDecoder.TryDecode(frame, format, out var decoded, out _)
            && decoded is not null
            && decoded.Metadata.ElementType == AlacChannelElementType.SingleChannel
            && decoded.Metadata.IsCompressed
            && decoded.Pcm.ChannelCount == 1
            && decoded.Pcm.InterleavedLittleEndianBytes.Length == 8
            && decoded.Pcm.InterleavedLittleEndianBytes.All(static b => b == 0)
            && decoded.Pcm.ChannelStatistics[0].ZeroSampleCount == 4;
    }

    public static bool DecodesCompressedAlacNonZeroResidualsToPcm()
    {
        var format = AlacTestFrames.CreateFormat(4);
        var frame = AlacTestFrames.CreateCompressedStereoSimpleFrame();
        var expectedPcm = AlacTestFrames.CreateExpectedPcm((2, -2), (0, 0), (0, 0), (0, 0));

        return AlacFrameDecoder.TryDecode(frame, format, out var decoded, out _)
            && decoded is not null
            && decoded.Pcm.InterleavedLittleEndianBytes.SequenceEqual(expectedPcm)
            && decoded.Pcm.ChannelStatistics[0].MaximumSample == 2
            && decoded.Pcm.ChannelStatistics[0].ZeroSampleCount == 3
            && decoded.Pcm.ChannelStatistics[1].MinimumSample == -2
            && decoded.Pcm.ChannelStatistics[1].ZeroSampleCount == 3;
    }

    public static bool DecodesCompressedAlacK2ExtraBitsWithoutBitDrift()
    {
        var format = new RaopAudioFormat(
            PayloadType: 96,
            SamplesPerFrame: 2,
            CompatibleVersion: 0,
            SampleSize: 16,
            Pb: 40,
            Mb: 512,
            Kb: 14,
            Channels: 1,
            MaxRun: 255,
            MaxFrameBytes: 0,
            AverageBitRate: 0,
            SampleRate: 44100);
        var frame = AlacTestFrames.CreateCompressedMonoK2ExtraBitsFrame();
        var expectedPcm = AlacTestFrames.CreateExpectedPcm((short)-3, (short)1);

        return AlacFrameDecoder.TryDecode(frame, format, out var decoded, out _)
            && decoded is not null
            && decoded.Pcm.InterleavedLittleEndianBytes.SequenceEqual(expectedPcm)
            && decoded.Pcm.ChannelStatistics[0].MinimumSample == -3
            && decoded.Pcm.ChannelStatistics[0].MaximumSample == 1;
    }

    public static bool DecodesCompressedAlacStereoDecorrelatedFrameToPcm()
    {
        var format = AlacTestFrames.CreateFormat(1);
        var frame = AlacTestFrames.CreateCompressedStereoDecorrelatedSingleSampleFrame();
        var expectedPcm = AlacTestFrames.CreateExpectedPcm((4, 2));

        return AlacFrameDecoder.TryDecode(frame, format, out var decoded, out _)
            && decoded is not null
            && decoded.Pcm.InterleavedLittleEndianBytes.SequenceEqual(expectedPcm)
            && decoded.Pcm.ChannelStatistics[0].FirstSample == 4
            && decoded.Pcm.ChannelStatistics[1].FirstSample == 2;
    }

    private static byte[] Hex(string value)
    {
        var bytes = new byte[value.Length / 2];
        for (var i = 0; i < bytes.Length; i++)
        {
            bytes[i] = Convert.ToByte(value.Substring(i * 2, 2), 16);
        }

        return bytes;
    }

    private static byte[] DmapText(string tag, string value)
    {
        return DmapTag(tag, Encoding.UTF8.GetBytes(value));
    }

    private static byte[] DmapContainer(string tag, params byte[][] children)
    {
        return DmapTag(tag, children.SelectMany(static child => child).ToArray());
    }

    private static byte[] DmapTag(string tag, byte[] payload)
    {
        var bytes = new byte[8 + payload.Length];
        Encoding.ASCII.GetBytes(tag).CopyTo(bytes, 0);
        BinaryPrimitives.WriteUInt32BigEndian(bytes.AsSpan(4, 4), checked((uint)payload.Length));
        payload.CopyTo(bytes, 8);
        return bytes;
    }

    private static byte[] BitsToBytes(string bits)
    {
        var bytes = new byte[(bits.Length + 7) / 8];
        for (var i = 0; i < bits.Length; i++)
        {
            if (bits[i] == '1')
            {
                bytes[i / 8] |= (byte)(1 << (7 - (i % 8)));
            }
        }

        return bytes;
    }

    private static byte[] CreateBcryptRsaFullPrivateBlob(RSAParameters parameters)
    {
        var modulusBytes = parameters.Modulus?.Length ?? throw new InvalidOperationException("RSA modulus is missing.");
        var primeBytes = modulusBytes / 2;
        var exponent = parameters.Exponent ?? throw new InvalidOperationException("RSA public exponent is missing.");
        var components = new[]
        {
            exponent,
            PadLeft(parameters.Modulus, modulusBytes),
            PadLeft(parameters.P, primeBytes),
            PadLeft(parameters.Q, primeBytes),
            PadLeft(parameters.DP, primeBytes),
            PadLeft(parameters.DQ, primeBytes),
            PadLeft(parameters.InverseQ, primeBytes),
            PadLeft(parameters.D, modulusBytes)
        };

        var blobLength = 24 + components.Sum(static c => c.Length);
        var blob = new byte[blobLength];
        BinaryPrimitives.WriteUInt32LittleEndian(blob.AsSpan(0, 4), 0x33415352);
        BinaryPrimitives.WriteUInt32LittleEndian(blob.AsSpan(4, 4), checked((uint)(modulusBytes * 8)));
        BinaryPrimitives.WriteUInt32LittleEndian(blob.AsSpan(8, 4), checked((uint)exponent.Length));
        BinaryPrimitives.WriteUInt32LittleEndian(blob.AsSpan(12, 4), checked((uint)modulusBytes));
        BinaryPrimitives.WriteUInt32LittleEndian(blob.AsSpan(16, 4), checked((uint)primeBytes));
        BinaryPrimitives.WriteUInt32LittleEndian(blob.AsSpan(20, 4), checked((uint)primeBytes));

        var offset = 24;
        foreach (var component in components)
        {
            component.CopyTo(blob.AsSpan(offset));
            offset += component.Length;
        }

        return blob;
    }

    private static byte[] PadLeft(byte[]? value, int length)
    {
        if (value is null)
        {
            throw new InvalidOperationException("RSA private component is missing.");
        }

        if (value.Length == length)
        {
            return value;
        }

        if (value.Length > length)
        {
            return value[^length..];
        }

        var padded = new byte[length];
        value.CopyTo(padded.AsSpan(length - value.Length));
        return padded;
    }
}
