// SPDX-License-Identifier: GPL-3.0-or-later

namespace WinAirReceiver.Windows;

internal static class WindowsSmokeCommand
{
    private const string SmokeResultFileName = "smoke-result.txt";
    private const string SmokeDiagnosticsZipName = "winaireceiver-smoke-diagnostics.zip";

    public static bool TryRun(string[] args, out int exitCode)
    {
        exitCode = 0;
        if (!args.Contains("--smoke", StringComparer.OrdinalIgnoreCase))
        {
            return false;
        }

        try
        {
            var configDirectory = ReadOption(args, "--config-dir")
                ?? Path.Combine(Path.GetTempPath(), "WinAirReceiver", "smoke");
            Directory.CreateDirectory(configDirectory);

            var settingsStore = new WindowsReceiverSettingsStore(Path.Combine(configDirectory, "settings.json"));
            var loadResult = settingsStore.LoadOrCreate();
            var settings = loadResult.Settings with { ConfigDirectory = configDirectory };
            settingsStore.Save(settings);

            using var receiverHost = new ReceiverHost();
            var snapshot = ReceiverDiagnostics.Capture(receiverHost, settings, settingsStore.SettingsPath);
            var diagnosticsZipPath = Path.Combine(configDirectory, SmokeDiagnosticsZipName);
            DiagnosticsLogExporter.Export(diagnosticsZipPath, snapshot);

            var resultPath = Path.Combine(configDirectory, SmokeResultFileName);
            File.WriteAllText(resultPath, CreateResultText(snapshot, loadResult.Created, diagnosticsZipPath));
            exitCode = 0;
        }
        catch (Exception ex) when (ex is IOException
            or UnauthorizedAccessException
            or InvalidOperationException
            or ArgumentException
            or System.ComponentModel.Win32Exception)
        {
            try
            {
                var fallbackDirectory = ReadOption(args, "--config-dir");
                if (!string.IsNullOrWhiteSpace(fallbackDirectory))
                {
                    Directory.CreateDirectory(fallbackDirectory);
                    File.WriteAllText(Path.Combine(fallbackDirectory, SmokeResultFileName), "FAIL" + Environment.NewLine + ex);
                }
            }
            catch (Exception fallbackEx) when (fallbackEx is IOException
                or UnauthorizedAccessException
                or ArgumentException
                or System.ComponentModel.Win32Exception)
            {
            }

            exitCode = 2;
        }

        return true;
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

    private static string CreateResultText(
        ReceiverDiagnosticsSnapshot snapshot,
        bool settingsCreated,
        string diagnosticsZipPath)
    {
        return string.Join(
            Environment.NewLine,
            "PASS",
            $"capturedAt={snapshot.CapturedAt:O}",
            $"settingsCreated={settingsCreated}",
            $"state={snapshot.State}",
            $"receiverName={snapshot.Settings.ReceiverName}",
            $"rtspPort={snapshot.Settings.RtspPort}",
            $"dataFolder={snapshot.Settings.ConfigDirectory}",
            $"settingsPath={snapshot.SettingsPath}",
            $"diagnosticsZip={diagnosticsZipPath}",
            $"networkCandidates={snapshot.NetworkCandidates.Count}",
            $"networkError={snapshot.NetworkError}",
            $"audioDevices={snapshot.AudioDevices.Count}",
            $"audioDeviceError={snapshot.AudioDeviceError}",
            $"raopKeyConfigured={!string.IsNullOrWhiteSpace(snapshot.Settings.RaopKeyFile)}",
            string.Empty);
    }
}
