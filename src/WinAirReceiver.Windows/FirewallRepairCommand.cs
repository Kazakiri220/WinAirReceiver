// SPDX-License-Identifier: GPL-3.0-or-later

using System.Diagnostics;
using System.Runtime.InteropServices;

namespace WinAirReceiver.Windows;

internal static class FirewallRepairCommand
{
    private const string ApplyFirewallRuleOption = "--apply-firewall-rule";
    private const string FirewallProgramOption = "--firewall-program";
    private const int NetFwRuleDirIn = 1;
    private const int NetFwActionAllow = 1;
    private const int NetFwProfile2Private = 2;

    public static bool TryRun(string[] args, out int exitCode)
    {
        exitCode = 0;
        if (!args.Contains(ApplyFirewallRuleOption, StringComparer.OrdinalIgnoreCase))
        {
            return false;
        }

        var programPath = ReadOption(args, FirewallProgramOption) ?? Environment.ProcessPath;
        if (string.IsNullOrWhiteSpace(programPath))
        {
            exitCode = 2;
            return true;
        }

        exitCode = ApplyFirewallRule(programPath) ? 0 : 2;
        return true;
    }

    public static void LaunchElevatedRepairForCurrentExe()
    {
        var exePath = Environment.ProcessPath;
        if (string.IsNullOrWhiteSpace(exePath))
        {
            throw new InvalidOperationException("Current executable path is unavailable.");
        }

        var startInfo = new ProcessStartInfo(exePath)
        {
            UseShellExecute = true,
            Verb = "runas",
            WindowStyle = ProcessWindowStyle.Hidden
        };
        startInfo.ArgumentList.Add(ApplyFirewallRuleOption);
        startInfo.ArgumentList.Add(FirewallProgramOption);
        startInfo.ArgumentList.Add(exePath);

        using var process = Process.Start(startInfo);
    }

    private static bool ApplyFirewallRule(string programPath)
    {
        var fullProgramPath = Path.GetFullPath(programPath);
        if (!File.Exists(fullProgramPath))
        {
            return false;
        }

        return ApplyFirewallRuleWithCom(fullProgramPath);
    }

    private static bool ApplyFirewallRuleWithCom(string fullProgramPath)
    {
        object? policy = null;
        object? ruleToAdd = null;
        try
        {
            var policyType = Type.GetTypeFromProgID("HNetCfg.FwPolicy2");
            if (policyType is null)
            {
                return false;
            }

            policy = Activator.CreateInstance(policyType);
            if (policy is null)
            {
                return false;
            }

            if (HasEnabledPrivateInboundRuleForProgram(policy, fullProgramPath))
            {
                return true;
            }

            if (TryFindNamedProgramRule(policy, fullProgramPath, out var existingRule))
            {
                ConfigureFirewallRule(existingRule, fullProgramPath, preserveExistingPrivateOrBroaderProfile: true);
                return HasEnabledPrivateInboundRuleForProgram(policy, fullProgramPath);
            }

            var ruleType = Type.GetTypeFromProgID("HNetCfg.FWRule");
            if (ruleType is null)
            {
                return false;
            }

            ruleToAdd = Activator.CreateInstance(ruleType);
            if (ruleToAdd is null)
            {
                return false;
            }

            ConfigureFirewallRule(ruleToAdd, fullProgramPath, preserveExistingPrivateOrBroaderProfile: false);
            ((dynamic)policy).Rules.Add(ruleToAdd);
            return HasEnabledPrivateInboundRuleForProgram(policy, fullProgramPath);
        }
        catch (Exception ex) when (ex is COMException
            or InvalidCastException
            or InvalidOperationException
            or UnauthorizedAccessException
            or ArgumentException
            or System.ComponentModel.Win32Exception)
        {
            return false;
        }
        finally
        {
            ReleaseComObject(ruleToAdd);
            ReleaseComObject(policy);
        }
    }

    private static bool HasEnabledPrivateInboundRuleForProgram(object policy, string fullProgramPath)
    {
        foreach (dynamic rule in ((dynamic)policy).Rules)
        {
            if (RuleAllowsPrivateInboundForProgram(rule, fullProgramPath))
            {
                return true;
            }
        }

        return false;
    }

    private static bool TryFindNamedProgramRule(object policy, string fullProgramPath, out object ruleToUpdate)
    {
        foreach (dynamic rule in ((dynamic)policy).Rules)
        {
            if (RuleHasNameAndProgram(rule, ReceiverDefaults.ProductName, fullProgramPath))
            {
                ruleToUpdate = rule;
                return true;
            }
        }

        ruleToUpdate = null!;
        return false;
    }

    private static bool RuleAllowsPrivateInboundForProgram(dynamic rule, string fullProgramPath)
    {
        try
        {
            return RuleProgramMatches(rule, fullProgramPath)
                && (int)rule.Direction == NetFwRuleDirIn
                && (int)rule.Action == NetFwActionAllow
                && (bool)rule.Enabled
                && ProfilesIncludePrivate((int)rule.Profiles);
        }
        catch (Exception ex) when (ex is COMException
            or InvalidCastException
            or InvalidOperationException
            or ArgumentException)
        {
            return false;
        }
    }

    private static bool RuleHasNameAndProgram(dynamic rule, string ruleName, string fullProgramPath)
    {
        try
        {
            return string.Equals((string?)rule.Name, ruleName, StringComparison.Ordinal)
                && RuleProgramMatches(rule, fullProgramPath);
        }
        catch (Exception ex) when (ex is COMException
            or InvalidCastException
            or InvalidOperationException
            or ArgumentException)
        {
            return false;
        }
    }

    private static bool RuleProgramMatches(dynamic rule, string fullProgramPath)
    {
        var applicationName = (string?)rule.ApplicationName;
        return !string.IsNullOrWhiteSpace(applicationName)
            && string.Equals(Path.GetFullPath(applicationName), fullProgramPath, StringComparison.OrdinalIgnoreCase);
    }

    private static void ConfigureFirewallRule(object ruleObject, string fullProgramPath, bool preserveExistingPrivateOrBroaderProfile)
    {
        dynamic rule = ruleObject;
        rule.Name = ReceiverDefaults.ProductName;
        rule.Description = "Allow WinAirReceiver on private networks.";
        rule.ApplicationName = fullProgramPath;
        rule.Direction = NetFwRuleDirIn;
        rule.Action = NetFwActionAllow;
        rule.Enabled = true;

        if (!preserveExistingPrivateOrBroaderProfile || !ProfilesIncludePrivate((int)rule.Profiles))
        {
            rule.Profiles = NetFwProfile2Private;
        }
    }

    private static bool ProfilesIncludePrivate(int profiles)
    {
        return profiles == 0
            || profiles == int.MaxValue
            || (profiles & NetFwProfile2Private) != 0;
    }

    private static void ReleaseComObject(object? value)
    {
        if (value is not null && Marshal.IsComObject(value))
        {
            Marshal.ReleaseComObject(value);
        }
    }

    private static string? ReadOption(string[] args, string optionName)
    {
        for (var i = 0; i < args.Length; i++)
        {
            if (!string.Equals(args[i], optionName, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            return i + 1 < args.Length ? args[i + 1] : null;
        }

        return null;
    }
}
