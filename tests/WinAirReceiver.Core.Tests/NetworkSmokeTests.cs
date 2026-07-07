// SPDX-License-Identifier: GPL-3.0-or-later

using System.Net;
using System.Net.Sockets;
using WinAirReceiver.Network;

namespace WinAirReceiver.Core.Tests;

public static class NetworkSmokeTests
{
    public static bool AutomaticSelectionAdvertisesAllEligibleIpv4Interfaces()
    {
        var primary = new NetworkInterfaceCandidate(
            "Wi-Fi",
            "Wireless Adapter",
            "wifi-id",
            IPAddress.Parse("192.168.50.10"),
            IsSelected: true,
            "selected");
        var secondary = new NetworkInterfaceCandidate(
            "Ethernet",
            "Ethernet Adapter",
            "ethernet-id",
            IPAddress.Parse("10.0.0.10"),
            IsSelected: false,
            "eligible");
        var ipv6 = new NetworkInterfaceCandidate(
            "Wi-Fi",
            "Wireless Adapter",
            "wifi-id",
            IPAddress.Parse("fe80::1234"),
            IsSelected: false,
            "ipv6-auto-disabled",
            InterfaceIndex: 17);

        var selection = NetworkInterfaceSelector.CreateSelectionForTest([primary, secondary, ipv6], isAutomatic: true);

        return selection.PrimaryCandidate == primary
            && selection.IsAutomatic
            && selection.IsMultiInterface
            && selection.RtspListenAddress.Equals(IPAddress.Any)
            && selection.AdvertisedCandidates.SequenceEqual([primary, secondary]);
    }

    public static bool ExplicitSelectionAdvertisesOnlyRequestedInterface()
    {
        var selected = new NetworkInterfaceCandidate(
            "Wi-Fi",
            "Wireless Adapter",
            "wifi-id",
            IPAddress.Parse("192.168.50.10"),
            IsSelected: true,
            "selected");
        var secondary = new NetworkInterfaceCandidate(
            "Ethernet",
            "Ethernet Adapter",
            "ethernet-id",
            IPAddress.Parse("10.0.0.10"),
            IsSelected: false,
            "eligible");

        var selection = NetworkInterfaceSelector.CreateSelectionForTest([selected, secondary], isAutomatic: false);

        return selection.PrimaryCandidate == selected
            && !selection.IsAutomatic
            && !selection.IsMultiInterface
            && selection.RtspListenAddress.Equals(selected.Address)
            && selection.AdvertisedCandidates.SequenceEqual([selected]);
    }

    public static bool ExplicitIpv6LoopbackCanBeSelected()
    {
        if (!Socket.OSSupportsIPv6)
        {
            return true;
        }

        var candidates = NetworkInterfaceSelector.GetCandidates(IPAddress.IPv6Loopback.ToString());
        var selected = candidates.SingleOrDefault(static candidate => candidate.IsSelected);

        return selected is not null
            && selected.AddressFamily == AddressFamily.InterNetworkV6
            && IPAddress.IsLoopback(selected.Address)
            && string.Equals(selected.Reason, "selected", StringComparison.Ordinal);
    }
}
