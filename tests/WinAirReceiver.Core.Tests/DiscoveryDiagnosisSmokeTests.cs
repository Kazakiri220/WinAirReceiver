// SPDX-License-Identifier: GPL-3.0-or-later

using System.Net;
using WinAirReceiver.Diagnostics;

namespace WinAirReceiver.Core.Tests;

public static class DiscoveryDiagnosisSmokeTests
{
    public static bool ReportsHealthyDiscoveryInputs()
    {
        var findings = DiscoveryDiagnosis.Evaluate(new DiscoveryDiagnosisInput(
            FirewallAllowsCurrentExe: true,
            FirewallInspectionError: null,
            NetworkCategory: DiscoveryNetworkCategory.Private,
            NetworkCategoryError: null,
            MdnsPublisherRunning: true,
            RtspListenerRunning: true,
            AdvertisedInterfaces:
            [
                new DiscoveryInterfaceSummary(
                    "Wi-Fi",
                    "Intel Wi-Fi",
                    IPAddress.Parse("192.168.1.10"),
                    PrefixLength: 24,
                    IsVirtualOrVpn: false)
            ],
            LastSenderAddress: IPAddress.Parse("192.168.1.20")));

        return findings.Count == 6
            && findings.All(static finding => finding.Severity is DiscoveryFindingSeverity.Ok or DiscoveryFindingSeverity.Info)
            && findings.Any(static finding => finding.Id == "sender_subnet_ok");
    }

    public static bool ReportsFirewallBlockerWithFixAction()
    {
        var findings = DiscoveryDiagnosis.Evaluate(BaselineInput() with
        {
            FirewallAllowsCurrentExe = false
        });
        var firewall = findings.Single(static finding => finding.Id == "firewall_rule_missing");
        return firewall.Severity == DiscoveryFindingSeverity.Blocker
            && firewall.FixAction == DiscoveryDiagnosis.ApplyFirewallRuleFixAction;
    }

    public static bool ReportsPublicNetworkAndVirtualInterfaceWarnings()
    {
        var findings = DiscoveryDiagnosis.Evaluate(BaselineInput() with
        {
            NetworkCategory = DiscoveryNetworkCategory.Public,
            AdvertisedInterfaces =
            [
                new DiscoveryInterfaceSummary(
                    "vEthernet",
                    "Hyper-V Virtual Ethernet Adapter",
                    IPAddress.Parse("192.168.56.1"),
                    PrefixLength: 24,
                    IsVirtualOrVpn: true)
            ]
        });

        return findings.Any(static finding => finding.Id == "network_public" && finding.Severity == DiscoveryFindingSeverity.Warning)
            && findings.Any(static finding => finding.Id == "only_virtual_interfaces" && finding.Severity == DiscoveryFindingSeverity.Warning);
    }

    public static bool ReportsSenderSubnetMismatch()
    {
        var findings = DiscoveryDiagnosis.Evaluate(BaselineInput() with
        {
            LastSenderAddress = IPAddress.Parse("10.0.0.20")
        });

        return findings.Any(static finding => finding.Id == "sender_subnet_mismatch"
            && finding.Severity == DiscoveryFindingSeverity.Warning);
    }

    public static bool ReportsStoppedListenersAsBlockers()
    {
        var findings = DiscoveryDiagnosis.Evaluate(BaselineInput() with
        {
            MdnsPublisherRunning = false,
            RtspListenerRunning = false
        });

        return findings.Any(static finding => finding.Id == "mdns_not_running" && finding.Severity == DiscoveryFindingSeverity.Blocker)
            && findings.Any(static finding => finding.Id == "rtsp_not_running" && finding.Severity == DiscoveryFindingSeverity.Blocker);
    }

    private static DiscoveryDiagnosisInput BaselineInput()
    {
        return new DiscoveryDiagnosisInput(
            FirewallAllowsCurrentExe: true,
            FirewallInspectionError: null,
            NetworkCategory: DiscoveryNetworkCategory.Private,
            NetworkCategoryError: null,
            MdnsPublisherRunning: true,
            RtspListenerRunning: true,
            AdvertisedInterfaces:
            [
                new DiscoveryInterfaceSummary(
                    "Wi-Fi",
                    "Intel Wi-Fi",
                    IPAddress.Parse("192.168.1.10"),
                    PrefixLength: 24,
                    IsVirtualOrVpn: false)
            ],
            LastSenderAddress: IPAddress.Parse("192.168.1.20"));
    }
}
