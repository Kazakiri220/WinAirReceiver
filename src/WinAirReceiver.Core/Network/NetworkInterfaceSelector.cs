// SPDX-License-Identifier: GPL-3.0-or-later

using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;

namespace WinAirReceiver.Network;

public static class NetworkInterfaceSelector
{
    public static IReadOnlyList<NetworkInterfaceCandidate> GetCandidates(string? requestedAddress)
    {
        IPAddress? explicitAddress = null;
        if (!string.IsNullOrWhiteSpace(requestedAddress) && !IPAddress.TryParse(requestedAddress, out explicitAddress))
        {
            throw new ArgumentException($"Invalid IPv4 interface address: {requestedAddress}");
        }

        var candidates = new List<NetworkInterfaceCandidate>();

        foreach (var networkInterface in NetworkInterface.GetAllNetworkInterfaces())
        {
            var properties = networkInterface.GetIPProperties();
            foreach (var unicast in properties.UnicastAddresses)
            {
                if (unicast.Address.AddressFamily != AddressFamily.InterNetwork)
                {
                    continue;
                }

                var address = unicast.Address;
                var reason = GetAddressReason(networkInterface, address, explicitAddress);
                var selected = reason == "selected";
                candidates.Add(new NetworkInterfaceCandidate(
                    networkInterface.Name,
                    networkInterface.Description,
                    networkInterface.Id,
                    address,
                    selected,
                    reason));
            }
        }

        if (explicitAddress is not null && candidates.All(static c => !c.IsSelected))
        {
            throw new InvalidOperationException($"Requested IPv4 address was not found on an active interface: {explicitAddress}");
        }

        if (explicitAddress is null)
        {
            var selected = candidates.FirstOrDefault(static c => c.Reason == "eligible");
            if (selected is not null)
            {
                var index = candidates.IndexOf(selected);
                candidates[index] = selected with { IsSelected = true, Reason = "selected" };
            }
        }

        return candidates;
    }

    public static IPAddress SelectAddress(string? requestedAddress)
    {
        var candidates = GetCandidates(requestedAddress);
        var selected = candidates.FirstOrDefault(static c => c.IsSelected);
        if (selected is null)
        {
            throw new InvalidOperationException("No usable IPv4 interface was found. Use --interface <ip> to choose one explicitly.");
        }

        return selected.Address;
    }

    public static string GetStableDeviceId(IPAddress selectedAddress)
    {
        foreach (var networkInterface in NetworkInterface.GetAllNetworkInterfaces())
        {
            var hasAddress = networkInterface.GetIPProperties().UnicastAddresses.Any(a => a.Address.Equals(selectedAddress));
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

    private static string GetAddressReason(NetworkInterface networkInterface, IPAddress address, IPAddress? explicitAddress)
    {
        if (explicitAddress is not null)
        {
            return address.Equals(explicitAddress) ? "selected" : "not-requested";
        }

        if (networkInterface.OperationalStatus != OperationalStatus.Up)
        {
            return "interface-down";
        }

        if (IPAddress.IsLoopback(address))
        {
            return "loopback";
        }

        if (!IsPrivateIPv4(address))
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

    private static bool IsPrivateIPv4(IPAddress address)
    {
        var bytes = address.GetAddressBytes();
        return bytes[0] == 10
            || (bytes[0] == 172 && bytes[1] >= 16 && bytes[1] <= 31)
            || (bytes[0] == 192 && bytes[1] == 168)
            || (bytes[0] == 169 && bytes[1] == 254);
    }
}