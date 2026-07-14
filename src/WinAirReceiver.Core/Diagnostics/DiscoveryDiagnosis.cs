// SPDX-License-Identifier: GPL-3.0-or-later

using System.Net;
using System.Net.Sockets;

namespace WinAirReceiver.Diagnostics;

public static class DiscoveryDiagnosis
{
    public const string ApplyFirewallRuleFixAction = "apply_firewall_rule";

    public static IReadOnlyList<DiscoveryFinding> Evaluate(DiscoveryDiagnosisInput input)
    {
        var findings = new List<DiscoveryFinding>
        {
            EvaluateFirewall(input),
            EvaluateNetworkCategory(input),
            EvaluateMdns(input),
            EvaluateInterfaces(input),
            EvaluateSenderSubnet(input),
            EvaluateRtsp(input)
        };

        return findings;
    }

    private static DiscoveryFinding EvaluateFirewall(DiscoveryDiagnosisInput input)
    {
        if (!string.IsNullOrWhiteSpace(input.FirewallInspectionError))
        {
            return DiscoveryFinding.Warning(
                "firewall_unknown",
                "Could not inspect Windows Firewall rules. Check whether a third-party firewall is managing inbound traffic.");
        }

        return input.FirewallAllowsCurrentExe switch
        {
            true => DiscoveryFinding.Ok("firewall_rule_ok", "Windows Firewall has an enabled inbound rule for this executable."),
            false => DiscoveryFinding.Blocker(
                "firewall_rule_missing",
                "Windows Firewall does not have an enabled inbound rule for this executable on the current profile.",
                ApplyFirewallRuleFixAction),
            null => DiscoveryFinding.Info("firewall_not_checked", "Windows Firewall rule state was not checked.")
        };
    }

    private static DiscoveryFinding EvaluateNetworkCategory(DiscoveryDiagnosisInput input)
    {
        if (!string.IsNullOrWhiteSpace(input.NetworkCategoryError))
        {
            return DiscoveryFinding.Warning("network_category_unknown", "Could not determine whether the active network is Public or Private.");
        }

        return input.NetworkCategory switch
        {
            DiscoveryNetworkCategory.Private => DiscoveryFinding.Ok("network_private", "Active network profile is Private."),
            DiscoveryNetworkCategory.DomainAuthenticated => DiscoveryFinding.Ok("network_domain", "Active network profile is Domain."),
            DiscoveryNetworkCategory.Public => DiscoveryFinding.Warning("network_public", "Active network profile is Public; Windows commonly blocks inbound discovery/playback on Public networks."),
            _ => DiscoveryFinding.Info("network_category_not_checked", "Network profile was not checked.")
        };
    }

    private static DiscoveryFinding EvaluateMdns(DiscoveryDiagnosisInput input)
    {
        if (input.MdnsPublisherRunning == true)
        {
            return DiscoveryFinding.Ok("mdns_running", "mDNS publisher is running.");
        }

        if (input.MdnsPublisherRunning == false)
        {
            return DiscoveryFinding.Blocker("mdns_not_running", "mDNS publisher is not running, so Apple devices cannot discover the receiver.");
        }

        return DiscoveryFinding.Info("mdns_not_checked", "mDNS publisher state was not checked.");
    }

    private static DiscoveryFinding EvaluateInterfaces(DiscoveryDiagnosisInput input)
    {
        if (input.AdvertisedInterfaces.Count == 0)
        {
            return DiscoveryFinding.Blocker("no_advertised_interface", "No local network interface is currently advertised for AirPlay discovery.");
        }

        if (input.AdvertisedInterfaces.All(static candidate => candidate.IsVirtualOrVpn))
        {
            return DiscoveryFinding.Warning("only_virtual_interfaces", "Discovery is only advertising virtual or VPN interfaces; physical LAN devices may not see the receiver.");
        }

        return DiscoveryFinding.Ok("interfaces_ok", "At least one non-virtual local interface is advertised.");
    }

    private static DiscoveryFinding EvaluateSenderSubnet(DiscoveryDiagnosisInput input)
    {
        if (input.LastSenderAddress is null)
        {
            return DiscoveryFinding.Info("sender_subnet_unknown", "No sender has connected yet, so subnet comparison is not available.");
        }

        if (input.AdvertisedInterfaces.Any(candidate => SharesSubnet(candidate, input.LastSenderAddress)))
        {
            return DiscoveryFinding.Ok("sender_subnet_ok", "Last sender address is on an advertised subnet.");
        }

        return DiscoveryFinding.Warning("sender_subnet_mismatch", "Last sender address does not appear to share a subnet with any advertised interface.");
    }

    private static DiscoveryFinding EvaluateRtsp(DiscoveryDiagnosisInput input)
    {
        if (input.RtspListenerRunning == true)
        {
            return DiscoveryFinding.Ok("rtsp_running", "RTSP listener is running.");
        }

        if (input.RtspListenerRunning == false)
        {
            return DiscoveryFinding.Blocker("rtsp_not_running", "RTSP listener is not running, so discovered senders cannot connect.");
        }

        return DiscoveryFinding.Info("rtsp_not_checked", "RTSP listener state was not checked.");
    }

    private static bool SharesSubnet(DiscoveryInterfaceSummary candidate, IPAddress senderAddress)
    {
        var prefixLength = candidate.PrefixLength;
        if (!prefixLength.HasValue
            || candidate.Address.AddressFamily != AddressFamily.InterNetwork
            || senderAddress.AddressFamily != AddressFamily.InterNetwork
            || prefixLength.Value is < 0 or > 32)
        {
            return false;
        }

        var candidateBytes = candidate.Address.GetAddressBytes();
        var senderBytes = senderAddress.GetAddressBytes();
        var fullBytes = prefixLength.Value / 8;
        var remainingBits = prefixLength.Value % 8;

        for (var i = 0; i < fullBytes; i++)
        {
            if (candidateBytes[i] != senderBytes[i])
            {
                return false;
            }
        }

        if (remainingBits == 0)
        {
            return true;
        }

        var mask = (byte)(0xff << (8 - remainingBits));
        return (candidateBytes[fullBytes] & mask) == (senderBytes[fullBytes] & mask);
    }
}

public sealed record DiscoveryDiagnosisInput(
    bool? FirewallAllowsCurrentExe,
    string? FirewallInspectionError,
    DiscoveryNetworkCategory? NetworkCategory,
    string? NetworkCategoryError,
    bool? MdnsPublisherRunning,
    bool? RtspListenerRunning,
    IReadOnlyList<DiscoveryInterfaceSummary> AdvertisedInterfaces,
    IPAddress? LastSenderAddress);

public sealed record DiscoveryInterfaceSummary(
    string Name,
    string Description,
    IPAddress Address,
    int? PrefixLength,
    bool IsVirtualOrVpn);

public enum DiscoveryNetworkCategory
{
    Public,
    Private,
    DomainAuthenticated
}

public enum DiscoveryFindingSeverity
{
    Ok,
    Info,
    Warning,
    Blocker
}

public sealed record DiscoveryFinding(
    string Id,
    DiscoveryFindingSeverity Severity,
    string Message,
    string? FixAction = null)
{
    public static DiscoveryFinding Ok(string id, string message) => new(id, DiscoveryFindingSeverity.Ok, message);

    public static DiscoveryFinding Info(string id, string message) => new(id, DiscoveryFindingSeverity.Info, message);

    public static DiscoveryFinding Warning(string id, string message) => new(id, DiscoveryFindingSeverity.Warning, message);

    public static DiscoveryFinding Blocker(string id, string message, string? fixAction = null)
    {
        return new DiscoveryFinding(id, DiscoveryFindingSeverity.Blocker, message, fixAction);
    }
}
