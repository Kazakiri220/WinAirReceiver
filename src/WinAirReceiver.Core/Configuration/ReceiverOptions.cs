// SPDX-License-Identifier: GPL-3.0-or-later

namespace WinAirReceiver.Configuration;

public sealed record ReceiverOptions
{
    public string ReceiverName { get; init; } = ReceiverDefaults.DefaultReceiverName;

    public int RtspPort { get; init; } = ReceiverDefaults.DefaultRtspPort;

    public string? InterfaceAddress { get; init; }

    public string? ConfigDirectory { get; init; }

    public string? RaopKeyFile { get; init; }

    public bool ReplaceActiveSession { get; init; } = true;
}