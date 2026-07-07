// SPDX-License-Identifier: GPL-3.0-or-later

using System.Net;

namespace WinAirReceiver.Control;

public sealed record DacpRemoteControlSession(
    string DacpId,
    string ActiveRemote,
    string? RemoteIp,
    DateTimeOffset UpdatedAt,
    IPAddress? LocalAddress = null)
{
    public int DacpIdLength => DacpId.Length;

    public int ActiveRemoteLength => ActiveRemote.Length;

    public bool SameControlIdentity(DacpRemoteControlSession other)
    {
        return string.Equals(DacpId, other.DacpId, StringComparison.Ordinal)
            && string.Equals(ActiveRemote, other.ActiveRemote, StringComparison.Ordinal)
            && string.Equals(RemoteIp, other.RemoteIp, StringComparison.Ordinal)
            && SameAddress(LocalAddress, other.LocalAddress);
    }

    private static bool SameAddress(IPAddress? left, IPAddress? right)
    {
        if (left is null || right is null)
        {
            return left is null && right is null;
        }

        return left.AddressFamily == right.AddressFamily
            && left.GetAddressBytes().SequenceEqual(right.GetAddressBytes())
            && (left.AddressFamily != System.Net.Sockets.AddressFamily.InterNetworkV6 || left.ScopeId == right.ScopeId);
    }
}
