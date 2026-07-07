// SPDX-License-Identifier: GPL-3.0-or-later

namespace WinAirReceiver.Configuration;

public sealed record ReceiverOptions
{
    public string ReceiverName { get; init; } = ReceiverDefaults.DefaultReceiverName;

    public int RtspPort { get; init; } = ReceiverDefaults.DefaultRtspPort;

    public string? InterfaceAddress { get; init; }

    public string? ConfigDirectory { get; init; }

    public string? RaopKeyFile { get; init; }

    public string? AirPlayPassword { get; init; }

    public string? AudioOutputDeviceId { get; init; }

    public bool FollowDefaultAudioOutputDevice { get; init; } = true;

    public bool ReplaceActiveSession { get; init; } = true;
}
