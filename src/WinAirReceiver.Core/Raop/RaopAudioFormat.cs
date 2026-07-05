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
    public static bool TryCreate(RaopFmtp fmtp, out RaopAudioFormat? format, out string? error)
    {
        format = null;
        error = null;

        if (fmtp.Values.Count < 12)
        {
            error = "fmtp requires at least 12 ALAC values.";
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
