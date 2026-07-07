// SPDX-License-Identifier: GPL-3.0-or-later

namespace WinAirReceiver.Windows;

internal sealed record NetworkChangeRecoveryRequest(
    string Reason,
    int ChangeCount,
    DateTimeOffset RequestedAt);
