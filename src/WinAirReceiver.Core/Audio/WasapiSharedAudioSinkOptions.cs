// SPDX-License-Identifier: GPL-3.0-or-later

namespace WinAirReceiver.Audio;

public sealed record WasapiSharedAudioSinkOptions
{
    public string? OutputDeviceId { get; init; }

    public bool FollowDefaultOutputDevice { get; init; } = true;

    public bool FallbackToDefaultWhenSelectedUnavailable { get; init; } = true;
}
