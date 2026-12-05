// SPDX-License-Identifier: GPL-3.0-or-later

namespace WinAirReceiver.Windows;

internal static class Program
{
    [STAThread]
    private static int Main(string[] args)
    {
        var configDirectory = ReadOption(args, "--config-dir");
        var nativeIntegrationOptions = NativeIntegrationStartupOptions.Create(
            configDirectory,
            HasOption(args, "--portable"));
        FatalErrorReporter.Install(configDirectory);

        if (FirewallRepairCommand.TryRun(args, out var firewallRepairExitCode))
        {
            return firewallRepairExitCode;
        }

        if (WindowsSmokeCommand.TryRun(args, out var smokeExitCode))
        {
            return smokeExitCode;
        }

        if (LoopbackCaptureSmokeCommand.TryRun(args, out var loopbackSmokeExitCode))
        {
            return loopbackSmokeExitCode;
        }

        if (SenderDiscoverySmokeCommand.TryRun(args, out var senderDiscoverySmokeExitCode))
        {
            return senderDiscoverySmokeExitCode;
        }

        try
        {
            Application.SetHighDpiMode(HighDpiMode.PerMonitorV2);
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.Run(new TrayApplicationContext(
                configDirectory,
                nativeIntegrationOptions,
                startMinimized: HasOption(args, "--minimized")));
            return 0;
        }
        catch (Exception ex) when (ex is IOException
            or UnauthorizedAccessException
            or InvalidOperationException
            or ArgumentException
            or System.ComponentModel.Win32Exception
            or System.Runtime.InteropServices.ExternalException)
        {
            FatalErrorReporter.Report(ex, "main");
            return 2;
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

    private static bool HasOption(string[] args, string optionName)
    {
        return args.Any(arg => string.Equals(arg, optionName, StringComparison.OrdinalIgnoreCase));
    }
}
