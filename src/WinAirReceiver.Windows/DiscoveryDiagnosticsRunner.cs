// SPDX-License-Identifier: GPL-3.0-or-later

using System.Net;
using System.Net.NetworkInformation;
using System.Runtime.InteropServices;
using WinAirReceiver.Diagnostics;
using WinAirReceiver.Network;

namespace WinAirReceiver.Windows;

internal static class DiscoveryDiagnosticsRunner
{
    public static IReadOnlyList<DiscoveryFinding> Capture(ReceiverHost receiverHost, WindowsReceiverSettings settings)
    {
        var firewall = WindowsFirewallInspector.TryCheckCurrentExeAllowed();
        var networkCategory = WindowsNetworkCategoryProbe.TryGetActiveNetworkCategory();
        IReadOnlyList<NetworkInterfaceCandidate> candidates;
        try
        {
            candidates = NetworkInterfaceSelector.GetSelection(settings.InterfaceAddress).AdvertisedCandidates;
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
        {
            candidates = [];
        }

        var input = new DiscoveryDiagnosisInput(
            FirewallAllowsCurrentExe: firewall.Allowed,
            FirewallInspectionError: firewall.Error,
            NetworkCategory: networkCategory.Category,
            NetworkCategoryError: networkCategory.Error,
            MdnsPublisherRunning: receiverHost.State == ReceiverHostState.Running,
            RtspListenerRunning: receiverHost.State == ReceiverHostState.Running,
            AdvertisedInterfaces: candidates.Select(ToDiscoveryInterface).ToArray(),
            LastSenderAddress: TryParseAddress(receiverHost.RemoteControlStatus.RemoteIp));
        return DiscoveryDiagnosis.Evaluate(input);
    }

    private static DiscoveryInterfaceSummary ToDiscoveryInterface(NetworkInterfaceCandidate candidate)
    {
        return new DiscoveryInterfaceSummary(
            candidate.InterfaceName,
            candidate.InterfaceDescription,
            candidate.Address,
            TryGetPrefixLength(candidate.Address),
            IsVirtualOrVpn(candidate));
    }

    private static bool IsVirtualOrVpn(NetworkInterfaceCandidate candidate)
    {
        return string.Equals(candidate.Reason, "virtual-or-vpn", StringComparison.OrdinalIgnoreCase)
            || candidate.InterfaceDescription.Contains("virtual", StringComparison.OrdinalIgnoreCase)
            || candidate.InterfaceDescription.Contains("hyper-v", StringComparison.OrdinalIgnoreCase)
            || candidate.InterfaceDescription.Contains("vpn", StringComparison.OrdinalIgnoreCase)
            || candidate.InterfaceDescription.Contains("tap", StringComparison.OrdinalIgnoreCase);
    }

    private static int? TryGetPrefixLength(IPAddress address)
    {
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

            foreach (var unicast in properties.UnicastAddresses)
            {
                if (unicast.Address.AddressFamily == address.AddressFamily
                    && unicast.Address.GetAddressBytes().SequenceEqual(address.GetAddressBytes()))
                {
                    return unicast.PrefixLength;
                }
            }
        }

        return null;
    }

    private static IPAddress? TryParseAddress(string? value)
    {
        return IPAddress.TryParse(value, out var address) ? address : null;
    }
}

internal sealed record FirewallInspectionResult(bool? Allowed, string? Error);

internal static class WindowsFirewallInspector
{
    public static FirewallInspectionResult TryCheckCurrentExeAllowed()
    {
        try
        {
            var exePath = Environment.ProcessPath;
            if (string.IsNullOrWhiteSpace(exePath))
            {
                return new FirewallInspectionResult(null, "process_path_unavailable");
            }

            var policyType = Type.GetTypeFromProgID("HNetCfg.FwPolicy2");
            if (policyType is null)
            {
                return new FirewallInspectionResult(null, "firewall_com_unavailable");
            }

            dynamic? policy = Activator.CreateInstance(policyType);
            if (policy is null)
            {
                return new FirewallInspectionResult(null, "firewall_policy_unavailable");
            }

            try
            {
                var currentProfiles = (int)policy.CurrentProfileTypes;
                foreach (dynamic rule in policy.Rules)
                {
                    if (RuleAllowsCurrentExe(rule, exePath, currentProfiles))
                    {
                        return new FirewallInspectionResult(true, null);
                    }
                }
            }
            finally
            {
                if (Marshal.IsComObject(policy))
                {
                    Marshal.ReleaseComObject(policy);
                }
            }

            return new FirewallInspectionResult(false, null);
        }
        catch (Exception ex) when (ex is COMException
            or InvalidCastException
            or InvalidOperationException
            or UnauthorizedAccessException
            or System.ComponentModel.Win32Exception)
        {
            return new FirewallInspectionResult(null, ex.GetType().Name);
        }
    }

    private static bool RuleAllowsCurrentExe(dynamic rule, string exePath, int currentProfiles)
    {
        try
        {
            var applicationName = (string?)rule.ApplicationName;
            if (string.IsNullOrWhiteSpace(applicationName)
                || !Path.GetFullPath(applicationName).Equals(Path.GetFullPath(exePath), StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }

            var direction = (int)rule.Direction;
            var action = (int)rule.Action;
            var enabled = (bool)rule.Enabled;
            var profiles = (int)rule.Profiles;
            return direction == 1
                && action == 1
                && enabled
                && (profiles == 0 || (profiles & currentProfiles) != 0);
        }
        catch (Exception ex) when (ex is COMException
            or InvalidCastException
            or InvalidOperationException
            or ArgumentException)
        {
            return false;
        }
    }
}

internal sealed record NetworkCategoryProbeResult(DiscoveryNetworkCategory? Category, string? Error);

internal static class WindowsNetworkCategoryProbe
{
    private static readonly Guid NetworkListManagerClsid = new("DCB00C01-570F-4A9B-8D69-199FDBA5723B");

    public static NetworkCategoryProbeResult TryGetActiveNetworkCategory()
    {
        try
        {
            var managerType = Type.GetTypeFromCLSID(NetworkListManagerClsid);
            if (managerType is null)
            {
                return new NetworkCategoryProbeResult(null, "network_list_manager_unavailable");
            }

            dynamic? manager = Activator.CreateInstance(managerType);
            if (manager is null)
            {
                return new NetworkCategoryProbeResult(null, "network_list_manager_unavailable");
            }

            try
            {
                var sawPrivate = false;
                var sawDomain = false;
                foreach (dynamic connection in manager.GetNetworkConnections())
                {
                    dynamic network = connection.GetNetwork();
                    var category = (int)network.GetCategory();
                    if (category == 0)
                    {
                        return new NetworkCategoryProbeResult(DiscoveryNetworkCategory.Public, null);
                    }

                    sawPrivate |= category == 1;
                    sawDomain |= category == 2;
                }

                if (sawDomain)
                {
                    return new NetworkCategoryProbeResult(DiscoveryNetworkCategory.DomainAuthenticated, null);
                }

                if (sawPrivate)
                {
                    return new NetworkCategoryProbeResult(DiscoveryNetworkCategory.Private, null);
                }

                return new NetworkCategoryProbeResult(null, "no_active_network_connections");
            }
            finally
            {
                if (Marshal.IsComObject(manager))
                {
                    Marshal.ReleaseComObject(manager);
                }
            }
        }
        catch (Exception ex) when (ex is COMException
            or InvalidCastException
            or InvalidOperationException
            or UnauthorizedAccessException
            or System.ComponentModel.Win32Exception)
        {
            return new NetworkCategoryProbeResult(null, ex.GetType().Name);
        }
    }
}
