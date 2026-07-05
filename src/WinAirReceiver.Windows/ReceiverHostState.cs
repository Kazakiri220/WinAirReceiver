// SPDX-License-Identifier: GPL-3.0-or-later

namespace WinAirReceiver.Windows;

internal enum ReceiverHostState
{
    Stopped,
    Starting,
    Running,
    Stopping,
    Faulted
}
