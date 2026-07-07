// SPDX-License-Identifier: GPL-3.0-or-later

namespace WinAirReceiver.Control;

public interface IDacpRemoteControlSink
{
    void UpdateSession(DacpRemoteControlSession session);

    void ClearSession(DacpRemoteControlSession? session, string reason);
}
