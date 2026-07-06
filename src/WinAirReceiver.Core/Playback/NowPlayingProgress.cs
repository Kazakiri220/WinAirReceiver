// SPDX-License-Identifier: GPL-3.0-or-later

namespace WinAirReceiver.Playback;

public sealed record NowPlayingProgress(
    long StartRtpTime,
    long CurrentRtpTime,
    long EndRtpTime,
    int SampleRate)
{
    public TimeSpan Position => TimeSpan.FromSeconds(Math.Max(0, CurrentRtpTime - StartRtpTime) / (double)SampleRate);

    public TimeSpan Duration => TimeSpan.FromSeconds(Math.Max(0, EndRtpTime - StartRtpTime) / (double)SampleRate);
}
