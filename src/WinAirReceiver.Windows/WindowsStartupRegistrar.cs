// SPDX-License-Identifier: GPL-3.0-or-later

using Microsoft.Win32;

namespace WinAirReceiver.Windows;

internal static class WindowsStartupRegistrar
{
    private const string RunKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string ValueName = ReceiverDefaults.ProductName;

    public static string BuildRunCommand(string executablePath, string? explicitConfigDirectory)
    {
        var fullExe = Path.GetFullPath(executablePath);
        if (string.IsNullOrWhiteSpace(explicitConfigDirectory))
        {
            return $"\"{fullExe}\" --minimized";
        }

        var fullConfig = Path.GetFullPath(explicitConfigDirectory);
        return $"\"{fullExe}\" --config-dir \"{fullConfig}\" --minimized";
    }

    public static bool IsEnabled()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunKeyPath, writable: false);
            return key?.GetValue(ValueName) is string value && !string.IsNullOrWhiteSpace(value);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            return false;
        }
    }

    public static bool TrySetEnabled(bool enabled, string? explicitConfigDirectory, out string? error)
    {
        error = null;
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunKeyPath, writable: true)
                ?? Registry.CurrentUser.CreateSubKey(RunKeyPath, writable: true);
            if (key is null)
            {
                error = "Could not open Windows startup registry key.";
                return false;
            }

            if (enabled)
            {
                var exePath = Environment.ProcessPath;
                if (string.IsNullOrWhiteSpace(exePath))
                {
                    error = "Could not determine executable path.";
                    return false;
                }

                key.SetValue(ValueName, BuildRunCommand(exePath, explicitConfigDirectory), RegistryValueKind.String);
            }
            else
            {
                key.DeleteValue(ValueName, throwOnMissingValue: false);
            }

            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException or ArgumentException)
        {
            error = ex.Message;
            return false;
        }
    }
}
