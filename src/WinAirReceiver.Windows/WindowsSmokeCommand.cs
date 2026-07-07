// SPDX-License-Identifier: GPL-3.0-or-later

using System.Text.Json;

namespace WinAirReceiver.Windows;

internal static class WindowsSmokeCommand
{
    private const string SmokeResultFileName = "smoke-result.txt";
    private const string SmokeDiagnosticsZipName = "winaireceiver-smoke-diagnostics.zip";
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = true
    };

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
            var requireNoRaopKey = HasOption(args, "--require-no-raop-key");
            Directory.CreateDirectory(configDirectory);

            var settingsStore = new WindowsReceiverSettingsStore(Path.Combine(configDirectory, "settings.json"));
            var loadResult = settingsStore.LoadOrCreate();
            var settings = loadResult.Settings with { ConfigDirectory = configDirectory };
            settings = settingsStore.Save(settings);
            var requireNoRaopKeySatisfied = !requireNoRaopKey
                || string.IsNullOrWhiteSpace(settings.RaopKeyFile);
            var settingsMigrationSmoke = RunSettingsMigrationSmoke(configDirectory);
            var networkChangeRecoverySmoke = RunNetworkChangeRecoverySmoke();
            var networkChangeRecoveryPolicySmoke = RunNetworkChangeRecoveryPolicySmoke();

            using var receiverHost = new ReceiverHost();
            var snapshot = ReceiverDiagnostics.Capture(receiverHost, settings, settingsStore.SettingsPath);
            var diagnosticsZipPath = Path.Combine(configDirectory, SmokeDiagnosticsZipName);
            DiagnosticsLogExporter.Export(diagnosticsZipPath, snapshot);

            var resultPath = Path.Combine(configDirectory, SmokeResultFileName);
            File.WriteAllText(resultPath, CreateResultText(
                snapshot,
                loadResult.Created,
                loadResult.Migrated,
                diagnosticsZipPath,
                settingsMigrationSmoke,
                networkChangeRecoverySmoke,
                networkChangeRecoveryPolicySmoke,
                requireNoRaopKey,
                requireNoRaopKeySatisfied));
            exitCode = settingsMigrationSmoke.Succeeded
                && networkChangeRecoverySmoke.Succeeded
                && networkChangeRecoveryPolicySmoke.Succeeded
                && requireNoRaopKeySatisfied
                ? 0
                : 2;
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

    private static bool HasOption(string[] args, string optionName)
    {
        return args.Any(arg => string.Equals(arg, optionName, StringComparison.OrdinalIgnoreCase));
    }

    private static string CreateResultText(
        ReceiverDiagnosticsSnapshot snapshot,
        bool settingsCreated,
        bool settingsMigrated,
        string diagnosticsZipPath,
        SettingsMigrationSmokeResult settingsMigrationSmoke,
        NetworkChangeRecoverySmokeResult networkChangeRecoverySmoke,
        NetworkChangeRecoveryPolicySmokeResult networkChangeRecoveryPolicySmoke,
        bool requireNoRaopKey,
        bool requireNoRaopKeySatisfied)
    {
        var succeeded = settingsMigrationSmoke.Succeeded
            && networkChangeRecoverySmoke.Succeeded
            && networkChangeRecoveryPolicySmoke.Succeeded
            && requireNoRaopKeySatisfied;

        return string.Join(
            Environment.NewLine,
            succeeded ? "PASS" : "FAIL",
            $"capturedAt={snapshot.CapturedAt:O}",
            $"settingsCreated={settingsCreated}",
            $"settingsMigrated={settingsMigrated}",
            $"settingsVersion={snapshot.Settings.SettingsVersion}",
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
            $"requireNoRaopKey={requireNoRaopKey}",
            $"requireNoRaopKeySatisfied={requireNoRaopKeySatisfied}",
            $"developmentRaopKeyAutoDetect={snapshot.Settings.DevelopmentRaopKeyAutoDetect}",
            $"airPlayPasswordConfigured={!string.IsNullOrWhiteSpace(snapshot.Settings.AirPlayPassword)}",
            $"airPlayPasswordProtected={!string.IsNullOrWhiteSpace(snapshot.Settings.ProtectedAirPlayPassword)}",
            $"settingsMigrationSmoke={settingsMigrationSmoke.Succeeded}",
            $"settingsMigrationMigrated={settingsMigrationSmoke.Migrated}",
            $"settingsMigrationLegacyPasswordRestored={settingsMigrationSmoke.LegacyPasswordRestored}",
            $"settingsMigrationPlaintextRemoved={settingsMigrationSmoke.PlaintextRemoved}",
            $"settingsMigrationProtectedPasswordWritten={settingsMigrationSmoke.ProtectedPasswordWritten}",
            $"settingsMigrationReloadedProtectedPassword={settingsMigrationSmoke.ReloadedProtectedPassword}",
            $"settingsResetClearedPassword={settingsMigrationSmoke.ResetClearedPassword}",
            $"settingsResetClearedRaopKey={settingsMigrationSmoke.ResetClearedRaopKey}",
            $"networkChangeRecoverySmoke={networkChangeRecoverySmoke.Succeeded}",
            $"networkChangeRecoverySignaled={networkChangeRecoverySmoke.Signaled}",
            $"networkChangeRecoveryRequestCount={networkChangeRecoverySmoke.RequestCount}",
            $"networkChangeRecoveryChangeCount={networkChangeRecoverySmoke.ChangeCount}",
            $"networkChangeRecoveryReason={networkChangeRecoverySmoke.Reason}",
            $"networkChangeRecoveryError={networkChangeRecoverySmoke.Error}",
            $"networkChangeRecoveryPolicySmoke={networkChangeRecoveryPolicySmoke.Succeeded}",
            $"networkChangeRecoveryPolicyRunningRequested={networkChangeRecoveryPolicySmoke.RunningRequested}",
            $"networkChangeRecoveryPolicyFaultedRequested={networkChangeRecoveryPolicySmoke.FaultedRequested}",
            $"networkChangeRecoveryPolicyStoppedRequested={networkChangeRecoveryPolicySmoke.StoppedRequested}",
            $"networkChangeRecoveryPolicyStoppedNotRequested={networkChangeRecoveryPolicySmoke.StoppedNotRequested}",
            $"networkChangeRecoveryPolicyStartingRequested={networkChangeRecoveryPolicySmoke.StartingRequested}",
            $"networkChangeRecoveryPolicyRunningActivePlaybackSkipped={networkChangeRecoveryPolicySmoke.RunningActivePlaybackSkipped}",
            $"networkChangeRecoveryPolicyRunningStalePlaybackSkipped={networkChangeRecoveryPolicySmoke.RunningStalePlaybackSkipped}",
            $"networkChangeRecoveryPolicyRunningNoPlaybackSkipped={networkChangeRecoveryPolicySmoke.RunningNoPlaybackSkipped}",
            $"networkChangeRecoveryPolicyStoppedActivePlaybackSkipped={networkChangeRecoveryPolicySmoke.StoppedActivePlaybackSkipped}",
            $"dacpRemoteControlSession={snapshot.RemoteControl.HasSession}",
            string.Empty);
    }

    private static SettingsMigrationSmokeResult RunSettingsMigrationSmoke(string configDirectory)
    {
        var smokeDirectory = Path.Combine(configDirectory, "settings-migration-smoke");
        Directory.CreateDirectory(smokeDirectory);
        var settingsPath = Path.Combine(smokeDirectory, "settings.json");
        const string legacyPassword = "legacy-smoke-password";
        File.WriteAllText(
            settingsPath,
            JsonSerializer.Serialize(
                new Dictionary<string, object?>
                {
                    ["receiverName"] = "Legacy Smoke Receiver",
                    ["rtspPort"] = 5050,
                    ["configDirectory"] = smokeDirectory,
                    ["airPlayPassword"] = legacyPassword,
                    ["followDefaultAudioOutputDevice"] = true,
                    ["startReceiverOnLaunch"] = false
                },
                JsonOptions));

        var store = new WindowsReceiverSettingsStore(settingsPath);
        var loadResult = store.LoadOrCreate();
        var migratedJson = File.ReadAllText(settingsPath);
        var plaintextRemoved = !migratedJson.Contains(legacyPassword, StringComparison.Ordinal)
            && !migratedJson.Contains("\"airPlayPassword\"", StringComparison.OrdinalIgnoreCase);
        var protectedPasswordWritten = migratedJson.Contains("\"protectedAirPlayPassword\"", StringComparison.OrdinalIgnoreCase);

        var reloaded = store.LoadOrCreate().Settings;
        var reset = store.Reset(smokeDirectory);
        var resetJson = File.ReadAllText(settingsPath);
        var resetClearedPassword = string.IsNullOrWhiteSpace(reset.AirPlayPassword)
            && string.IsNullOrWhiteSpace(reset.ProtectedAirPlayPassword)
            && !resetJson.Contains(legacyPassword, StringComparison.Ordinal);
        var resetClearedRaopKey = string.IsNullOrWhiteSpace(reset.RaopKeyFile)
            && !reset.DevelopmentRaopKeyAutoDetect
            && !resetJson.Contains("raop-key.b64", StringComparison.OrdinalIgnoreCase)
            && !resetJson.Contains(".secrets", StringComparison.OrdinalIgnoreCase);

        return new SettingsMigrationSmokeResult(
            Migrated: loadResult.Migrated,
            LegacyPasswordRestored: string.Equals(loadResult.Settings.AirPlayPassword, legacyPassword, StringComparison.Ordinal),
            PlaintextRemoved: plaintextRemoved,
            ProtectedPasswordWritten: protectedPasswordWritten,
            ReloadedProtectedPassword: string.Equals(reloaded.AirPlayPassword, legacyPassword, StringComparison.Ordinal),
            ResetClearedPassword: resetClearedPassword,
            ResetClearedRaopKey: resetClearedRaopKey);
    }

    private static NetworkChangeRecoverySmokeResult RunNetworkChangeRecoverySmoke()
    {
        try
        {
            var gate = new object();
            var requests = new List<NetworkChangeRecoveryRequest>();
            using var signaled = new ManualResetEventSlim();
            using var recovery = new NetworkChangeRecoveryService(TimeSpan.FromMilliseconds(25), subscribeToSystemEvents: false);
            recovery.RecoveryRequested += (_, request) =>
            {
                lock (gate)
                {
                    requests.Add(request);
                }

                signaled.Set();
            };

            recovery.NotifyNetworkChangedForTest("address_changed");
            recovery.NotifyNetworkChangedForTest("network_available");
            var wasSignaled = signaled.Wait(TimeSpan.FromSeconds(2));
            Thread.Sleep(100);

            NetworkChangeRecoveryRequest? request;
            int requestCount;
            lock (gate)
            {
                request = requests.FirstOrDefault();
                requestCount = requests.Count;
            }

            return new NetworkChangeRecoverySmokeResult(
                Signaled: wasSignaled,
                RequestCount: requestCount,
                ChangeCount: request?.ChangeCount,
                Reason: request?.Reason,
                Error: null);
        }
        catch (Exception ex) when (ex is InvalidOperationException or ObjectDisposedException or ArgumentException)
        {
            return new NetworkChangeRecoverySmokeResult(
                Signaled: false,
                RequestCount: 0,
                ChangeCount: null,
                Reason: null,
                Error: ex.Message);
        }
    }

    private static NetworkChangeRecoveryPolicySmokeResult RunNetworkChangeRecoveryPolicySmoke()
    {
        var now = DateTimeOffset.UtcNow;
        var activePlaybackWindow = TimeSpan.FromSeconds(2);

        return new NetworkChangeRecoveryPolicySmokeResult(
            RunningRequested: NetworkChangeRecoveryPolicy.ShouldRecover(true, ReceiverHostState.Running),
            FaultedRequested: NetworkChangeRecoveryPolicy.ShouldRecover(true, ReceiverHostState.Faulted),
            StoppedRequested: NetworkChangeRecoveryPolicy.ShouldRecover(true, ReceiverHostState.Stopped),
            StoppedNotRequested: NetworkChangeRecoveryPolicy.ShouldRecover(false, ReceiverHostState.Stopped),
            StartingRequested: NetworkChangeRecoveryPolicy.ShouldRecover(true, ReceiverHostState.Starting),
            RunningActivePlaybackSkipped: NetworkChangeRecoveryPolicy.ShouldSkipRestartForActivePlayback(
                true,
                ReceiverHostState.Running,
                now - TimeSpan.FromMilliseconds(500),
                now,
                activePlaybackWindow),
            RunningStalePlaybackSkipped: NetworkChangeRecoveryPolicy.ShouldSkipRestartForActivePlayback(
                true,
                ReceiverHostState.Running,
                now - TimeSpan.FromSeconds(5),
                now,
                activePlaybackWindow),
            RunningNoPlaybackSkipped: NetworkChangeRecoveryPolicy.ShouldSkipRestartForActivePlayback(
                true,
                ReceiverHostState.Running,
                null,
                now,
                activePlaybackWindow),
            StoppedActivePlaybackSkipped: NetworkChangeRecoveryPolicy.ShouldSkipRestartForActivePlayback(
                true,
                ReceiverHostState.Stopped,
                now - TimeSpan.FromMilliseconds(500),
                now,
                activePlaybackWindow));
    }

    private sealed record SettingsMigrationSmokeResult(
        bool Migrated,
        bool LegacyPasswordRestored,
        bool PlaintextRemoved,
        bool ProtectedPasswordWritten,
        bool ReloadedProtectedPassword,
        bool ResetClearedPassword,
        bool ResetClearedRaopKey)
    {
        public bool Succeeded => Migrated
            && LegacyPasswordRestored
            && PlaintextRemoved
            && ProtectedPasswordWritten
            && ReloadedProtectedPassword
            && ResetClearedPassword
            && ResetClearedRaopKey;
    }

    private sealed record NetworkChangeRecoverySmokeResult(
        bool Signaled,
        int RequestCount,
        int? ChangeCount,
        string? Reason,
        string? Error)
    {
        public bool Succeeded => Signaled
            && RequestCount == 1
            && ChangeCount == 2
            && string.Equals(Reason, "network_available", StringComparison.Ordinal)
            && string.IsNullOrWhiteSpace(Error);
    }

    private sealed record NetworkChangeRecoveryPolicySmokeResult(
        bool RunningRequested,
        bool FaultedRequested,
        bool StoppedRequested,
        bool StoppedNotRequested,
        bool StartingRequested,
        bool RunningActivePlaybackSkipped,
        bool RunningStalePlaybackSkipped,
        bool RunningNoPlaybackSkipped,
        bool StoppedActivePlaybackSkipped)
    {
        public bool Succeeded => RunningRequested
            && FaultedRequested
            && StoppedRequested
            && !StoppedNotRequested
            && !StartingRequested
            && RunningActivePlaybackSkipped
            && !RunningStalePlaybackSkipped
            && !RunningNoPlaybackSkipped
            && !StoppedActivePlaybackSkipped;
    }
}
