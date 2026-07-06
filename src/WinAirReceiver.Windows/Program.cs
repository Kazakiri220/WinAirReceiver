// SPDX-License-Identifier: GPL-3.0-or-later

namespace WinAirReceiver.Windows;

internal static class Program
{
    [STAThread]
    private static int Main(string[] args)
    {
        if (WindowsSmokeCommand.TryRun(args, out var smokeExitCode))
        {
            return smokeExitCode;
        }

        Application.SetHighDpiMode(HighDpiMode.SystemAware);
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        Application.Run(new TrayApplicationContext());
        return 0;
    }
}
