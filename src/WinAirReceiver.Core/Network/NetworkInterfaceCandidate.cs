// SPDX-License-Identifier: GPL-3.0-or-later

using System.Net;

namespace WinAirReceiver.Network;

public sealed record NetworkInterfaceCandidate(
    string InterfaceName,
    string InterfaceDescription,
    string InterfaceId,
    IPAddress Address,
    bool IsSelected,
    string Reason);