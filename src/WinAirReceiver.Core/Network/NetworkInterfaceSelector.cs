// SPDX-License-Identifier: GPL-3.0-or-later

using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;

namespace WinAirReceiver.Network;

public static class NetworkInterfaceSelector
{
    public static IReadOnlyList<NetworkInterfaceCandidate> GetCandidates(string? requestedAddress)
    {
        var explicitAddress = ParseRequestedAddress(requestedAddress);
        return GetCandidates(explicitAddress);
    }

    public static NetworkInterfaceSelection GetSelection(string? requestedAddress)
    {
        var explicitAddress = ParseRequestedAddress(requestedAddress);
        var candidates = GetCandidates(explicitAddress);
        return CreateSelection(candidates, explicitAddress is null);
    }

    public static NetworkInterfaceCandidate SelectCandidate(string? requestedAddress)
    {
        return GetSelection(requestedAddress).PrimaryCandidate;
    }

    public static IPAddress SelectAddress(string? requestedAddress)
    {
        return SelectCandidate(requestedAddress).Address;
    }

    internal static NetworkInterfaceSelection CreateSelectionForTest(
        IReadOnlyList<NetworkInterfaceCandidate> candidates,
        bool isAutomatic)
    {
        return CreateSelection(candidates, isAutomatic);
    }

    private static IReadOnlyList<NetworkInterfaceCandidate> GetCandidates(IPAddress? explicitAddress)
    {
        var candidates = new List<NetworkInterfaceCandidate>();

        foreach (var networkInterface in NetworkInterface.GetAllNetworkInterfaces())
        {
            IPInterfaceProperties properties;
            try
            {
                properties = networkInterface.GetIPProperties();
            }
            catch (NetworkInformationException)
            {
                continue;
            }

            var ipv6InterfaceIndex = GetIpv6InterfaceIndex(properties);
            foreach (var unicast in properties.UnicastAddresses)
            {
                if (unicast.Address.AddressFamily is not AddressFamily.InterNetwork and not AddressFamily.InterNetworkV6)
                {
                    continue;
                }

                var address = NormalizeCandidateAddress(unicast.Address, ipv6InterfaceIndex);
                var reason = explicitAddress is null
                    ? GetAutomaticAddressReason(networkInterface, address)
                    : "not-requested";
                candidates.Add(new NetworkInterfaceCandidate(
                    networkInterface.Name,
                    networkInterface.Description,
                    networkInterface.Id,
                    address,
                    IsSelected: false,
                    reason,
                    address.AddressFamily == AddressFamily.InterNetworkV6 ? ipv6InterfaceIndex : null));
            }
        }

        if (explicitAddress is not null)
        {
            var selectedIndex = candidates.FindIndex(candidate => AddressMatchesRequest(candidate.Address, explicitAddress, candidate.InterfaceIndex));
            if (selectedIndex < 0)
            {
                throw new InvalidOperationException($"Requested interface address was not found on a local interface: {explicitAddress}");
            }

            candidates[selectedIndex] = candidates[selectedIndex] with { IsSelected = true, Reason = "selected" };
            return candidates;
        }

        var selected = candidates.FirstOrDefault(static c => c.Reason == "eligible");
        if (selected is not null)
        {
            var index = candidates.IndexOf(selected);
            candidates[index] = selected with { IsSelected = true, Reason = "selected" };
        }

        return candidates;
    }

    public static string GetStableDeviceId(IPAddress selectedAddress)
    {
        foreach (var networkInterface in NetworkInterface.GetAllNetworkInterfaces())
        {
            var properties = networkInterface.GetIPProperties();
            var hasAddress = properties.UnicastAddresses.Any(a => SameAddressBytes(a.Address, selectedAddress));
            if (!hasAddress)
            {
                continue;
            }

            var bytes = networkInterface.GetPhysicalAddress().GetAddressBytes();
            if (bytes.Length >= 6 && bytes.Any(static b => b != 0))
            {
                return string.Concat(bytes.Take(6).Select(static b => b.ToString("X2", System.Globalization.CultureInfo.InvariantCulture)));
            }
        }

        var fallback = System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(Environment.MachineName + selectedAddress));
        return string.Concat(fallback.Take(6).Select(static b => b.ToString("X2", System.Globalization.CultureInfo.InvariantCulture)));
    }

    private static IPAddress? ParseRequestedAddress(string? requestedAddress)
    {
        if (string.IsNullOrWhiteSpace(requestedAddress))
        {
            return null;
        }

        if (!IPAddress.TryParse(requestedAddress.Trim(), out var explicitAddress))
        {
            throw new ArgumentException($"Invalid interface address: {requestedAddress}");
        }

        return explicitAddress;
    }

    private static NetworkInterfaceSelection CreateSelection(
        IReadOnlyList<NetworkInterfaceCandidate> candidates,
        bool isAutomatic)
    {
        var primary = candidates.FirstOrDefault(static c => c.IsSelected);
        if (primary is null)
        {
            throw new InvalidOperationException("No usable IPv4 interface was found. Use --interface <ip> to choose a local IPv4 or IPv6 address explicitly.");
        }

        var advertisedCandidates = isAutomatic
            ? candidates.Where(static c => c.IsSelected || IsAutomaticAdvertisedCandidate(c)).ToArray()
            : [primary];
        if (advertisedCandidates.Length == 0)
        {
            advertisedCandidates = [primary];
        }

        var rtspListenAddress = ResolveRtspListenAddress(primary, advertisedCandidates, isAutomatic);
        return new NetworkInterfaceSelection(candidates, primary, advertisedCandidates, rtspListenAddress, isAutomatic);
    }

    private static bool IsAutomaticAdvertisedCandidate(NetworkInterfaceCandidate candidate)
    {
        return candidate.AddressFamily == AddressFamily.InterNetwork
            && string.Equals(candidate.Reason, "eligible", StringComparison.Ordinal);
    }

    private static IPAddress ResolveRtspListenAddress(
        NetworkInterfaceCandidate primary,
        IReadOnlyList<NetworkInterfaceCandidate> advertisedCandidates,
        bool isAutomatic)
    {
        if (isAutomatic
            && advertisedCandidates.Count > 1
            && primary.AddressFamily == AddressFamily.InterNetwork
            && advertisedCandidates.All(static c => c.AddressFamily == AddressFamily.InterNetwork))
        {
            return IPAddress.Any;
        }

        return primary.Address;
    }

    private static long? GetIpv6InterfaceIndex(IPInterfaceProperties properties)
    {
        try
        {
            return properties.GetIPv6Properties().Index;
        }
        catch (NetworkInformationException)
        {
            return null;
        }
    }

    private static IPAddress NormalizeCandidateAddress(IPAddress address, long? ipv6InterfaceIndex)
    {
        if (address.AddressFamily != AddressFamily.InterNetworkV6
            || address.ScopeId > 0
            || ipv6InterfaceIndex is not > 0
            || !address.IsIPv6LinkLocal)
        {
            return address;
        }

        var scopedAddress = new IPAddress(address.GetAddressBytes());
        scopedAddress.ScopeId = ipv6InterfaceIndex.Value;
        return scopedAddress;
    }

    private static string GetAutomaticAddressReason(NetworkInterface networkInterface, IPAddress address)
    {
        if (networkInterface.OperationalStatus != OperationalStatus.Up)
        {
            return "interface-down";
        }

        if (IPAddress.IsLoopback(address))
        {
            return "loopback";
        }

        if (address.AddressFamily == AddressFamily.InterNetworkV6)
        {
            return "ipv6-auto-disabled";
        }

        if (address.AddressFamily != AddressFamily.InterNetwork || !IsPrivateIPv4(address))
        {
            return "not-private-ipv4";
        }

        var description = networkInterface.Description.ToLowerInvariant();
        if (description.Contains("virtual", StringComparison.Ordinal)
            || description.Contains("hyper-v", StringComparison.Ordinal)
            || description.Contains("vmware", StringComparison.Ordinal)
            || description.Contains("virtualbox", StringComparison.Ordinal)
            || description.Contains("vpn", StringComparison.Ordinal)
            || description.Contains("tap", StringComparison.Ordinal)
            || description.Contains("tunnel", StringComparison.Ordinal))
        {
            return "virtual-or-vpn";
        }

        return "eligible";
    }

    private static bool AddressMatchesRequest(IPAddress candidateAddress, IPAddress requestedAddress, long? candidateInterfaceIndex)
    {
        if (!SameAddressBytes(candidateAddress, requestedAddress))
        {
            return false;
        }

        if (requestedAddress.AddressFamily != AddressFamily.InterNetworkV6 || requestedAddress.ScopeId <= 0)
        {
            return true;
        }

        return candidateAddress.ScopeId == requestedAddress.ScopeId
            || candidateInterfaceIndex == requestedAddress.ScopeId;
    }

    private static bool SameAddressBytes(IPAddress left, IPAddress right)
    {
        return left.AddressFamily == right.AddressFamily
            && left.GetAddressBytes().SequenceEqual(right.GetAddressBytes());
    }

    private static bool IsPrivateIPv4(IPAddress address)
    {
        var bytes = address.GetAddressBytes();
        return bytes[0] == 10
            || (bytes[0] == 172 && bytes[1] >= 16 && bytes[1] <= 31)
            || (bytes[0] == 192 && bytes[1] == 168)
            || (bytes[0] == 169 && bytes[1] == 254);
    }
}
