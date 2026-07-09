// SPDX-License-Identifier: GPL-3.0-or-later

using WinAirReceiver.Sdp;

namespace WinAirReceiver.Raop;

public sealed record RaopAudioFormat(
    int PayloadType,
    int SamplesPerFrame,
    int CompatibleVersion,
    int SampleSize,
    int Pb,
    int Mb,
    int Kb,
    int Channels,
    int MaxRun,
    int MaxFrameBytes,
    int AverageBitRate,
    int SampleRate)
{
    public const int MaxSamplesPerFrame = 16384;
    private const int MinSampleRate = 8000;
    private const int MaxSampleRate = 192000;

    public static bool TryCreate(RaopFmtp fmtp, out RaopAudioFormat? format, out string? error)
    {
        format = null;
        error = null;

        if (fmtp.Values.Count < 12)
        {
            error = "fmtp requires at least 12 ALAC values.";
            return false;
        }

        // Every fmtp value is attacker-chosen network input; these four drive buffer
        // allocations and checked size arithmetic, so they must be bounded before use.
        var samplesPerFrame = fmtp.Values[1];
        if (samplesPerFrame is < 1 or > MaxSamplesPerFrame)
        {
            error = $"fmtp samples-per-frame {samplesPerFrame} is outside the supported range 1..{MaxSamplesPerFrame}.";
            return false;
        }

        var sampleSize = fmtp.Values[3];
        if (sampleSize != 16)
        {
            error = $"fmtp sample size {sampleSize} is unsupported; only 16-bit ALAC is supported.";
            return false;
        }

        var channels = fmtp.Values[7];
        if (channels is not (1 or 2))
        {
            error = $"fmtp channel count {channels} is unsupported; only mono and stereo are supported.";
            return false;
        }

        var sampleRate = fmtp.Values[11];
        if (sampleRate is < MinSampleRate or > MaxSampleRate)
        {
            error = $"fmtp sample rate {sampleRate} is outside the supported range {MinSampleRate}..{MaxSampleRate}.";
            return false;
        }

        format = new RaopAudioFormat(
            fmtp.Values[0],
            fmtp.Values[1],
            fmtp.Values[2],
            fmtp.Values[3],
            fmtp.Values[4],
            fmtp.Values[5],
            fmtp.Values[6],
            fmtp.Values[7],
            fmtp.Values[8],
            fmtp.Values[9],
            fmtp.Values[10],
            fmtp.Values[11]);

        return true;
    }
}
