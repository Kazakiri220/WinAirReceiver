// SPDX-License-Identifier: GPL-3.0-or-later

namespace WinAirReceiver.Mdns;

internal sealed record DnsQuestion(string Name, ushort Type, ushort Class);