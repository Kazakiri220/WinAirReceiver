// SPDX-License-Identifier: GPL-3.0-or-later

namespace WinAirReceiver.Control;

public sealed record DacpRemoteControlResult(
    DacpRemoteCommand Command,
    bool Succeeded,
    DacpRemoteEndpoint? Endpoint,
    int? StatusCode,
    string? Error)
{
    public static DacpRemoteControlResult Failed(DacpRemoteCommand command, string error)
    {
        return new DacpRemoteControlResult(command, false, null, null, error);
    }
}
