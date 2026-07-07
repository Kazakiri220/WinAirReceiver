// SPDX-License-Identifier: GPL-3.0-or-later

namespace WinAirReceiver.Mdns;

internal sealed record DnsResourceRecord(string Name, ushort Type, ushort Class, uint Ttl, byte[] Data, int DataOffset);
