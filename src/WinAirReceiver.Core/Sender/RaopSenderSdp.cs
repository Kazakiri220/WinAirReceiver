// SPDX-License-Identifier: GPL-3.0-or-later

using System.Globalization;
using WinAirReceiver.Raop;

namespace WinAirReceiver.Sender;

public static class RaopSenderSdp
{
    public static string CreateUnencryptedAnnouncement(RaopAudioFormat format)
    {
        return CreateAnnouncement(format, encryption: null);
    }

    public static string CreateAnnouncement(RaopAudioFormat format, RaopSenderEncryptionSession? encryption)
    {
        ArgumentNullException.ThrowIfNull(format);
        if (format.PayloadType is < 0 or > 127 || format.SampleSize != 16 || format.Channels is not (1 or 2))
        {
            throw new ArgumentException("RAOP sender SDP only supports 16-bit mono or stereo payload types.", nameof(format));
        }

        var payloadType = format.PayloadType.ToString(CultureInfo.InvariantCulture);
        var fmtp = string.Join(' ', new[]
        {
            format.SamplesPerFrame,
            format.CompatibleVersion,
            format.SampleSize,
            format.Pb,
            format.Mb,
            format.Kb,
            format.Channels,
            format.MaxRun,
            format.MaxFrameBytes,
            format.AverageBitRate,
            format.SampleRate
        }.Select(static value => value.ToString(CultureInfo.InvariantCulture)));
        var encryptionAttributes = encryption is null
            ? string.Empty
            : $"a=rsaaeskey:{encryption.EncryptedAesKeyBase64}\r\na=aesiv:{encryption.AesIvBase64}\r\n";
        return "v=0\r\n"
            + "o=WinAirReceiver 0 0 IN IP4 127.0.0.1\r\n"
            + "s=WinAirReceiver\r\n"
            + "c=IN IP4 0.0.0.0\r\n"
            + "t=0 0\r\n"
            + $"m=audio 0 RTP/AVP {payloadType}\r\n"
            + $"a=rtpmap:{payloadType} AppleLossless\r\n"
            + $"a=fmtp:{payloadType} {fmtp}\r\n"
            + encryptionAttributes;
    }
}
