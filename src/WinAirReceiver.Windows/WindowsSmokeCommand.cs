// SPDX-License-Identifier: GPL-3.0-or-later

using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using WinAirReceiver.Control;
using WinAirReceiver.Diagnostics;
using WinAirReceiver.Http;
using WinAirReceiver.Playback;
using WinAirReceiver.Windows.FileReceive;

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
            var settingsValidationSmoke = RunSettingsValidationSmoke(configDirectory);
            var networkChangeRecoverySmoke = RunNetworkChangeRecoverySmoke();
            var networkChangeRecoveryPolicySmoke = RunNetworkChangeRecoveryPolicySmoke();
            var fatalErrorSmoke = RunFatalErrorSmoke(configDirectory);
            var versionStampSmoke = RunVersionStampSmoke();
            var fileUploadSmoke = RunFileUploadSmoke(configDirectory);
            var statusPageSmoke = RunStatusPageSmoke(configDirectory);
            var receiverUiStateSmoke = RunReceiverUiStateSmoke();
            var systemMediaProjectionSmoke = RunSystemMediaProjectionSmoke();
            var toastNotificationGateSmoke = RunToastNotificationGateSmoke();
            var nativeIntegrationSmoke = RunNativeIntegrationSmoke();
            var notificationRegistrationSmoke = RunNotificationRegistrationSmoke(configDirectory);

            using var receiverHost = new ReceiverHost();
            var snapshot = ReceiverDiagnostics.Capture(receiverHost, settings, settingsStore.SettingsPath);
            var discoveryDiagnosisSmoke = RunDiscoveryDiagnosisSmoke(snapshot);
            var diagnosticsZipPath = Path.Combine(configDirectory, SmokeDiagnosticsZipName);
            DiagnosticsLogExporter.Export(diagnosticsZipPath, snapshot);

            var resultPath = Path.Combine(configDirectory, SmokeResultFileName);
            File.WriteAllText(resultPath, CreateResultText(
                snapshot,
                loadResult.Created,
                loadResult.Migrated,
                diagnosticsZipPath,
                settingsMigrationSmoke,
                settingsValidationSmoke,
                networkChangeRecoverySmoke,
                networkChangeRecoveryPolicySmoke,
                fatalErrorSmoke,
                versionStampSmoke,
                fileUploadSmoke,
                statusPageSmoke,
                receiverUiStateSmoke,
                systemMediaProjectionSmoke,
                toastNotificationGateSmoke,
                nativeIntegrationSmoke,
                notificationRegistrationSmoke,
                discoveryDiagnosisSmoke,
                requireNoRaopKey,
                requireNoRaopKeySatisfied));
            exitCode = settingsMigrationSmoke.Succeeded
                && settingsValidationSmoke.Succeeded
                && networkChangeRecoverySmoke.Succeeded
                && networkChangeRecoveryPolicySmoke.Succeeded
                && fatalErrorSmoke.Succeeded
                && versionStampSmoke.Succeeded
                && fileUploadSmoke.Succeeded
                && statusPageSmoke.Succeeded
                && receiverUiStateSmoke.Succeeded
                && systemMediaProjectionSmoke.Succeeded
                && toastNotificationGateSmoke.Succeeded
                && nativeIntegrationSmoke.Succeeded
                && notificationRegistrationSmoke.Succeeded
                && discoveryDiagnosisSmoke.Succeeded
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
        SettingsValidationSmokeResult settingsValidationSmoke,
        NetworkChangeRecoverySmokeResult networkChangeRecoverySmoke,
        NetworkChangeRecoveryPolicySmokeResult networkChangeRecoveryPolicySmoke,
        FatalErrorSmokeResult fatalErrorSmoke,
        VersionStampSmokeResult versionStampSmoke,
        FileUploadSmokeResult fileUploadSmoke,
        StatusPageSmokeResult statusPageSmoke,
        ReceiverUiStateSmokeResult receiverUiStateSmoke,
        SystemMediaProjectionSmokeResult systemMediaProjectionSmoke,
        ToastNotificationGateSmokeResult toastNotificationGateSmoke,
        NativeIntegrationSmokeResult nativeIntegrationSmoke,
        NotificationRegistrationSmokeResult notificationRegistrationSmoke,
        DiscoveryDiagnosisSmokeResult discoveryDiagnosisSmoke,
        bool requireNoRaopKey,
        bool requireNoRaopKeySatisfied)
    {
        var succeeded = settingsMigrationSmoke.Succeeded
            && settingsValidationSmoke.Succeeded
            && networkChangeRecoverySmoke.Succeeded
            && networkChangeRecoveryPolicySmoke.Succeeded
            && fatalErrorSmoke.Succeeded
            && versionStampSmoke.Succeeded
            && fileUploadSmoke.Succeeded
            && statusPageSmoke.Succeeded
            && receiverUiStateSmoke.Succeeded
            && systemMediaProjectionSmoke.Succeeded
            && toastNotificationGateSmoke.Succeeded
            && nativeIntegrationSmoke.Succeeded
            && notificationRegistrationSmoke.Succeeded
            && discoveryDiagnosisSmoke.Succeeded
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
            $"notificationFaultEnabled={snapshot.Settings.NotificationFaultEnabled}",
            $"notificationUnexpectedDisconnectEnabled={snapshot.Settings.NotificationUnexpectedDisconnectEnabled}",
            $"notificationSenderConnectedEnabled={snapshot.Settings.NotificationSenderConnectedEnabled}",
            $"dataFolder={snapshot.Settings.ConfigDirectory}",
            $"settingsPath={snapshot.SettingsPath}",
            $"diagnosticsZip={diagnosticsZipPath}",
            $"networkCandidates={snapshot.NetworkCandidates.Count}",
            $"networkError={snapshot.NetworkError}",
            $"audioDevices={snapshot.AudioDevices.Count}",
            $"audioDeviceError={snapshot.AudioDeviceError}",
            $"raopKeyConfigured={!string.IsNullOrWhiteSpace(snapshot.Settings.RaopKeyFile)}",
            $"bundledRaopCompatibilityKey={string.IsNullOrWhiteSpace(snapshot.Settings.RaopKeyFile)}",
            $"requireNoRaopKey={requireNoRaopKey}",
            $"requireNoRaopKeySatisfied={requireNoRaopKeySatisfied}",
            $"airPlayPasswordConfigured={!string.IsNullOrWhiteSpace(snapshot.Settings.AirPlayPassword)}",
            $"airPlayPasswordProtected={!string.IsNullOrWhiteSpace(snapshot.Settings.ProtectedAirPlayPassword)}",
            $"settingsMigrationSmoke={settingsMigrationSmoke.Succeeded}",
            $"settingsMigrationMigrated={settingsMigrationSmoke.Migrated}",
            $"settingsMigrationLegacyPasswordRestored={settingsMigrationSmoke.LegacyPasswordRestored}",
            $"settingsMigrationPlaintextRemoved={settingsMigrationSmoke.PlaintextRemoved}",
            $"settingsMigrationProtectedPasswordWritten={settingsMigrationSmoke.ProtectedPasswordWritten}",
            $"settingsMigrationReloadedProtectedPassword={settingsMigrationSmoke.ReloadedProtectedPassword}",
            $"settingsMigrationMqttPasswordProtected={settingsMigrationSmoke.MqttPasswordProtected}",
            $"settingsMigrationReloadedMqttPassword={settingsMigrationSmoke.ReloadedMqttPassword}",
            $"settingsResetClearedMqttPassword={settingsMigrationSmoke.ResetClearedMqttPassword}",
            $"settingsResetClearedPassword={settingsMigrationSmoke.ResetClearedPassword}",
            $"settingsResetClearedRaopKey={settingsMigrationSmoke.ResetClearedRaopKey}",
            $"settingsValidationSmoke={settingsValidationSmoke.Succeeded}",
            $"settingsValidationReceiverNameBytes={settingsValidationSmoke.ReceiverNameBytes}",
            $"settingsValidationInvalidPortDefaulted={settingsValidationSmoke.InvalidPortDefaulted}",
            $"settingsValidationLowPortPreserved={settingsValidationSmoke.LowPortPreserved}",
            $"settingsValidationWarnings={settingsValidationSmoke.WarningCount}",
            $"settingsValidationInvalidFilePreserved={settingsValidationSmoke.InvalidFilePreserved}",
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
            $"fatalErrorSmoke={fatalErrorSmoke.Succeeded}",
            $"fatalErrorPath={fatalErrorSmoke.Path}",
            $"fatalErrorRedacted={fatalErrorSmoke.Redacted}",
            $"fatalErrorHasStructure={fatalErrorSmoke.HasStructure}",
            $"versionStampSmoke={versionStampSmoke.Succeeded}",
            $"versionAssemblyVersion={versionStampSmoke.AssemblyVersion}",
            $"versionFileVersion={versionStampSmoke.FileVersion}",
            $"versionInformationalVersion={versionStampSmoke.InformationalVersion}",
            $"fileUploadSmoke={fileUploadSmoke.Succeeded}",
            $"fileUploadStoredByteEqual={fileUploadSmoke.StoredByteEqual}",
            $"fileUploadTraversalConfined={fileUploadSmoke.TraversalConfined}",
            $"fileUploadBrowserMultipartStored={fileUploadSmoke.BrowserMultipartStored}",
            $"fileUploadOversizeRejected={fileUploadSmoke.OversizeRejected}",
            $"fileUploadInsufficientStorageRejected={fileUploadSmoke.InsufficientStorageRejected}",
            $"fileUploadConcurrentBusyRejected={fileUploadSmoke.ConcurrentBusyRejected}",
            $"fileUploadIncomingHidden={fileUploadSmoke.IncomingHidden}",
            $"fileUploadStalePartCleaned={fileUploadSmoke.StalePartCleaned}",
            $"statusPageSmoke={statusPageSmoke.Succeeded}",
            $"statusPageJsonRedacted={statusPageSmoke.JsonRedacted}",
            $"statusPageArtworkEtag={statusPageSmoke.ArtworkEtag}",
            $"statusPageUploadOnlyPage={statusPageSmoke.UploadOnlyPage}",
            $"statusPageDisabledApiRejected={statusPageSmoke.DisabledApiRejected}",
            $"receiverUiStateSmoke={receiverUiStateSmoke.Succeeded}",
            $"receiverUiStateIdle={receiverUiStateSmoke.Idle}",
            $"receiverUiStateWaiting={receiverUiStateSmoke.Waiting}",
            $"receiverUiStatePlaying={receiverUiStateSmoke.Playing}",
            $"receiverUiStateFault={receiverUiStateSmoke.Fault}",
            $"receiverUiNotifyTrimmed={receiverUiStateSmoke.NotifyTrimmed}",
            $"systemMediaProjectionSmoke={systemMediaProjectionSmoke.Succeeded}",
            $"systemMediaProjectionDisplay={systemMediaProjectionSmoke.Display}",
            $"systemMediaProjectionPlayback={systemMediaProjectionSmoke.Playback}",
            $"systemMediaProjectionArtworkCopied={systemMediaProjectionSmoke.ArtworkCopied}",
            $"systemMediaProjectionCommandMapping={systemMediaProjectionSmoke.CommandMapping}",
            $"toastNotificationGateSmoke={toastNotificationGateSmoke.Succeeded}",
            $"toastNotificationFaultDebounced={toastNotificationGateSmoke.FaultDebounced}",
            $"toastNotificationDisconnectThreshold={toastNotificationGateSmoke.DisconnectThreshold}",
            $"toastNotificationConnectOptIn={toastNotificationGateSmoke.ConnectOptIn}",
            $"nativeIntegrationSmoke={nativeIntegrationSmoke.Succeeded}",
            $"nativeIntegrationMediaRefresh={nativeIntegrationSmoke.MediaRefresh}",
            $"nativeIntegrationMediaCommand={nativeIntegrationSmoke.MediaCommand}",
            $"nativeIntegrationMediaClear={nativeIntegrationSmoke.MediaClear}",
            $"nativeIntegrationToastEvents={nativeIntegrationSmoke.ToastEvents}",
            $"notificationRegistrationSmoke={notificationRegistrationSmoke.Succeeded}",
            $"notificationRegistrationPortableSkip={notificationRegistrationSmoke.PortableSkip}",
            $"notificationRegistrationManualEnable={notificationRegistrationSmoke.ManualEnable}",
            $"notificationRegistrationNormalStartup={notificationRegistrationSmoke.NormalStartup}",
            $"notificationRegistrationFailureState={notificationRegistrationSmoke.FailureState}",
            $"discoveryDiagnosisSmoke={discoveryDiagnosisSmoke.Succeeded}",
            $"discoveryDiagnosisFindingCount={discoveryDiagnosisSmoke.FindingCount}",
            $"discoveryDiagnosisStoppedRtspBlocker={discoveryDiagnosisSmoke.StoppedRtspBlocker}",
            $"discoveryDiagnosisFirewallFixAction={discoveryDiagnosisSmoke.FirewallFixAction}",
            $"dacpRemoteControlSession={snapshot.RemoteControl.HasSession}",
            string.Empty);
    }

    private static SettingsMigrationSmokeResult RunSettingsMigrationSmoke(string configDirectory)
    {
        var smokeDirectory = Path.Combine(configDirectory, "settings-migration-smoke");
        Directory.CreateDirectory(smokeDirectory);
        var settingsPath = Path.Combine(smokeDirectory, "settings.json");
        const string legacyPassword = "legacy-smoke-password";
        const string mqttPassword = "mqtt-smoke-password";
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

        _ = store.Save(loadResult.Settings with
        {
            MqttEnabled = true,
            MqttBrokerHost = "127.0.0.1",
            MqttUsername = "smoke-user",
            MqttPassword = mqttPassword
        });
        var mqttJson = File.ReadAllText(settingsPath);
        var mqttPasswordProtected = !mqttJson.Contains(mqttPassword, StringComparison.Ordinal)
            && !mqttJson.Contains("\"mqttPassword\"", StringComparison.OrdinalIgnoreCase)
            && mqttJson.Contains("\"protectedMqttPassword\"", StringComparison.OrdinalIgnoreCase);
        var reloaded = store.LoadOrCreate().Settings;
        var reset = store.Reset(smokeDirectory);
        var resetJson = File.ReadAllText(settingsPath);
        var resetClearedPassword = string.IsNullOrWhiteSpace(reset.AirPlayPassword)
            && string.IsNullOrWhiteSpace(reset.ProtectedAirPlayPassword)
            && !resetJson.Contains(legacyPassword, StringComparison.Ordinal);
        var resetClearedRaopKey = string.IsNullOrWhiteSpace(reset.RaopKeyFile)
            && !resetJson.Contains("raop-key.b64", StringComparison.OrdinalIgnoreCase)
            && !resetJson.Contains(".secrets", StringComparison.OrdinalIgnoreCase);
        var resetClearedMqttPassword = string.IsNullOrWhiteSpace(reset.MqttPassword)
            && string.IsNullOrWhiteSpace(reset.ProtectedMqttPassword)
            && !resetJson.Contains(mqttPassword, StringComparison.Ordinal);

        return new SettingsMigrationSmokeResult(
            Migrated: loadResult.Migrated,
            LegacyPasswordRestored: string.Equals(loadResult.Settings.AirPlayPassword, legacyPassword, StringComparison.Ordinal),
            PlaintextRemoved: plaintextRemoved,
            ProtectedPasswordWritten: protectedPasswordWritten,
            ReloadedProtectedPassword: string.Equals(reloaded.AirPlayPassword, legacyPassword, StringComparison.Ordinal),
            MqttPasswordProtected: mqttPasswordProtected,
            ReloadedMqttPassword: string.Equals(reloaded.MqttPassword, mqttPassword, StringComparison.Ordinal),
            ResetClearedMqttPassword: resetClearedMqttPassword,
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

    private static SettingsValidationSmokeResult RunSettingsValidationSmoke(string configDirectory)
    {
        var smokeDirectory = Path.Combine(configDirectory, "settings-validation-smoke");
        Directory.CreateDirectory(smokeDirectory);

        var invalidSettingsPath = Path.Combine(smokeDirectory, "invalid-settings.json");
        const int invalidPort = 70000;
        File.WriteAllText(
            invalidSettingsPath,
            JsonSerializer.Serialize(
                new Dictionary<string, object?>
                {
                    ["settingsVersion"] = WindowsReceiverSettingsStore.CurrentSettingsVersion,
                    ["receiverName"] = new string('你', 40),
                    ["rtspPort"] = invalidPort,
                    ["configDirectory"] = smokeDirectory,
                    ["followDefaultAudioOutputDevice"] = true
                },
                JsonOptions));

        var invalidStore = new WindowsReceiverSettingsStore(invalidSettingsPath);
        var invalidLoad = invalidStore.LoadOrCreate();
        var invalidJsonAfterLoad = File.ReadAllText(invalidSettingsPath);
        var receiverNameBytes = Encoding.UTF8.GetByteCount(invalidLoad.Settings.ReceiverName);
        var invalidPortDefaulted = invalidLoad.Settings.RtspPort == ReceiverDefaults.DefaultRtspPort;
        var invalidFilePreserved = invalidJsonAfterLoad.Contains($"\"rtspPort\": {invalidPort}", StringComparison.Ordinal)
            || invalidJsonAfterLoad.Contains($"\"rtspPort\":{invalidPort}", StringComparison.Ordinal);

        var lowPortSettingsPath = Path.Combine(smokeDirectory, "low-port-settings.json");
        File.WriteAllText(
            lowPortSettingsPath,
            JsonSerializer.Serialize(
                new Dictionary<string, object?>
                {
                    ["settingsVersion"] = WindowsReceiverSettingsStore.CurrentSettingsVersion,
                    ["receiverName"] = "Low Port Smoke",
                    ["rtspPort"] = 80,
                    ["configDirectory"] = smokeDirectory,
                    ["followDefaultAudioOutputDevice"] = true
                },
                JsonOptions));

        var lowPortLoad = new WindowsReceiverSettingsStore(lowPortSettingsPath).LoadOrCreate();
        var lowPortPreserved = lowPortLoad.Settings.RtspPort == 80
            && lowPortLoad.Settings.ValidationWarnings.Any(static warning => warning.Contains("below 1024", StringComparison.Ordinal));

        return new SettingsValidationSmokeResult(
            ReceiverNameBytes: receiverNameBytes,
            InvalidPortDefaulted: invalidPortDefaulted,
            LowPortPreserved: lowPortPreserved,
            WarningCount: invalidLoad.Settings.ValidationWarnings.Count + lowPortLoad.Settings.ValidationWarnings.Count,
            InvalidFilePreserved: invalidFilePreserved);
    }

    private static FatalErrorSmokeResult RunFatalErrorSmoke(string configDirectory)
    {
        try
        {
            var smokeDirectory = Path.Combine(configDirectory, "fatal-error-smoke");
            Directory.CreateDirectory(smokeDirectory);
            var exception = new InvalidOperationException(
                "fatal password=smoke-secret Authorization: Basic basic-secret .secrets\\raop-key.b64");
            var path = FatalErrorReporter.WriteFatalErrorForTest(exception, smokeDirectory, "smoke");
            var text = File.ReadAllText(path);
            var redacted = !text.Contains("smoke-secret", StringComparison.OrdinalIgnoreCase)
                && !text.Contains("basic-secret", StringComparison.OrdinalIgnoreCase)
                && !text.Contains(".secrets", StringComparison.OrdinalIgnoreCase)
                && !text.Contains("raop-key.b64", StringComparison.OrdinalIgnoreCase)
                && text.Contains(SensitiveLogRedactor.RedactedValue, StringComparison.Ordinal);
            var hasStructure = text.Contains("timestamp=", StringComparison.Ordinal)
                && text.Contains("source=smoke", StringComparison.Ordinal)
                && text.Contains("exceptionType=System.InvalidOperationException", StringComparison.Ordinal)
                && text.Contains("message=", StringComparison.Ordinal);
            return new FatalErrorSmokeResult(path, redacted, hasStructure, Error: null);
        }
        catch (Exception ex) when (ex is IOException
            or UnauthorizedAccessException
            or InvalidOperationException
            or ArgumentException
            or NotSupportedException
            or System.ComponentModel.Win32Exception)
        {
            return new FatalErrorSmokeResult(null, Redacted: false, HasStructure: false, Error: ex.Message);
        }
    }

    private static VersionStampSmokeResult RunVersionStampSmoke()
    {
        var assembly = typeof(WindowsSmokeCommand).Assembly;
        var assemblyVersion = assembly.GetName().Version?.ToString() ?? string.Empty;
        var informationalVersion = assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion
            ?? string.Empty;
        var versionCore = ReadVersionCore(informationalVersion);
        var expectedAssemblyVersion = versionCore is null
            ? null
            : $"{versionCore.Major}.{versionCore.Minor}.0.0";

        var processPath = Environment.ProcessPath;
        var fileVersion = string.Empty;
        var fileVersionChecked = false;
        if (!string.IsNullOrWhiteSpace(processPath)
            && Path.GetFileName(processPath).StartsWith("WinAirReceiver.Windows", StringComparison.OrdinalIgnoreCase))
        {
            fileVersionChecked = true;
            fileVersion = FileVersionInfo.GetVersionInfo(processPath).FileVersion ?? string.Empty;
        }

        return new VersionStampSmokeResult(
            AssemblyVersion: assemblyVersion,
            FileVersion: fileVersion,
            InformationalVersion: informationalVersion,
            AssemblyVersionMatchesMajorMinor: string.Equals(assemblyVersion, expectedAssemblyVersion, StringComparison.Ordinal),
            FileVersionChecked: fileVersionChecked,
            FileVersionStamped: !fileVersionChecked
                || (!string.IsNullOrWhiteSpace(fileVersion)
                    && !string.Equals(fileVersion, "1.0.0.0", StringComparison.Ordinal)));
    }

    private static Version? ReadVersionCore(string informationalVersion)
    {
        if (string.IsNullOrWhiteSpace(informationalVersion))
        {
            return null;
        }

        var suffixIndex = informationalVersion.IndexOfAny(['-', '+']);
        var versionText = suffixIndex < 0
            ? informationalVersion
            : informationalVersion[..suffixIndex];
        return Version.TryParse(versionText, out var version) ? version : null;
    }

    private static FileUploadSmokeResult RunFileUploadSmoke(string configDirectory)
    {
        try
        {
            var smokeDirectory = Path.Combine(configDirectory, "file-upload-smoke");
            var receiveRoot = Path.Combine(smokeDirectory, "received");
            var incoming = Path.Combine(receiveRoot, ".incoming");
            Directory.CreateDirectory(incoming);
            var stalePart = Path.Combine(incoming, "stale.part");
            File.WriteAllBytes(stalePart, [0x01, 0x02]);

            using var logger = new WindowsStructuredLogger(smokeDirectory);
            var handler = new ReceiveFolderUploadHandler(receiveRoot, logger, maxConcurrentUploads: 1);
            var stalePartCleaned = !File.Exists(stalePart);
            var incomingHidden = (new DirectoryInfo(incoming).Attributes & FileAttributes.Hidden) == FileAttributes.Hidden;
            var port = GetFreeTcpPort();
            var server = new HttpServer(IPAddress.Loopback, port, logger, handler, fileUploadEnabled: true, maxUploadBytes: 4096);
            using var cancellation = new CancellationTokenSource(TimeSpan.FromSeconds(10));
            var serverTask = server.RunAsync(cancellation.Token);

            try
            {
                WaitForPortAsync(port, cancellation.Token).GetAwaiter().GetResult();

                var body = Encoding.UTF8.GetBytes("hello");
                var putResponse = SendHttpRequestAsync(
                    port,
                    Encoding.ASCII.GetBytes(
                        "PUT /upload HTTP/1.1\r\n"
                        + "Host: 127.0.0.1\r\n"
                        + "X-Filename: ..%2F..%2F%E4%BD%A0.bin\r\n"
                        + $"Content-Length: {body.Length}\r\n"
                        + "\r\n").Concat(body).ToArray(),
                    cancellation.Token).GetAwaiter().GetResult();
                var storedPath = Path.Combine(receiveRoot, "你.bin");
                var storedByteEqual = putResponse.Contains("HTTP/1.1 201 Created", StringComparison.Ordinal)
                    && File.Exists(storedPath)
                    && File.ReadAllBytes(storedPath).SequenceEqual(body);
                var traversalConfined = Directory.EnumerateFiles(receiveRoot, "*", SearchOption.TopDirectoryOnly)
                    .Select(Path.GetFileName)
                    .Contains("你.bin", StringComparer.Ordinal);

                const string multipartBoundary = "WinAirReceiverSmoke";
                var multipartBody = Encoding.UTF8.GetBytes(
                    $"--{multipartBoundary}\r\n"
                    + "Content-Disposition: form-data; name=\"file\"; filename=\"browser.txt\"\r\nContent-Type: text/plain\r\n\r\n"
                    + "browser-body\r\n"
                    + $"--{multipartBoundary}\r\n"
                    + "Content-Disposition: form-data; name=\"file\"; filename=\"ignored.txt\"\r\n\r\n"
                    + "ignored-body\r\n"
                    + $"--{multipartBoundary}--\r\n");
                var multipartResponse = SendHttpRequestAsync(
                    port,
                    Encoding.ASCII.GetBytes(
                        "POST /upload HTTP/1.1\r\n"
                        + "Host: 127.0.0.1\r\n"
                        + $"Content-Type: multipart/form-data; boundary={multipartBoundary}\r\n"
                        + $"Content-Length: {multipartBody.Length}\r\n\r\n")
                        .Concat(multipartBody)
                        .ToArray(),
                    cancellation.Token).GetAwaiter().GetResult();
                var multipartStored = multipartResponse.Contains("HTTP/1.1 201 Created", StringComparison.Ordinal)
                    && multipartResponse.Contains("Only the first file was stored", StringComparison.Ordinal)
                    && File.Exists(Path.Combine(receiveRoot, "browser.txt"))
                    && File.ReadAllText(Path.Combine(receiveRoot, "browser.txt")) == "browser-body"
                    && !File.Exists(Path.Combine(receiveRoot, "ignored.txt"))
                    && !Directory.EnumerateFiles(incoming, "*.part", SearchOption.TopDirectoryOnly).Any();

                var oversizeResponse = SendHttpRequestAsync(
                    port,
                    Encoding.ASCII.GetBytes("PUT /upload HTTP/1.1\r\nHost: 127.0.0.1\r\nContent-Length: 4097\r\n\r\n"),
                    cancellation.Token).GetAwaiter().GetResult();
                var oversizeRejected = oversizeResponse.Contains("HTTP/1.1 413 Payload Too Large", StringComparison.Ordinal);

                var concurrentBusyRejected = RunConcurrentUploadBusySmoke(port, cancellation.Token);

                cancellation.Cancel();
                IgnoreExpectedShutdownAsync(serverTask).GetAwaiter().GetResult();

                var insufficientStorageRejected = RunInsufficientStorageSmoke(smokeDirectory);
                return new FileUploadSmokeResult(
                    StoredByteEqual: storedByteEqual,
                    TraversalConfined: traversalConfined,
                    BrowserMultipartStored: multipartStored,
                    OversizeRejected: oversizeRejected,
                    InsufficientStorageRejected: insufficientStorageRejected,
                    ConcurrentBusyRejected: concurrentBusyRejected,
                    IncomingHidden: incomingHidden,
                    StalePartCleaned: stalePartCleaned,
                    Error: null);
            }
            finally
            {
                cancellation.Cancel();
                IgnoreExpectedShutdownAsync(serverTask).GetAwaiter().GetResult();
            }
        }
        catch (Exception ex) when (ex is IOException
            or UnauthorizedAccessException
            or InvalidOperationException
            or ArgumentException
            or SocketException
            or TimeoutException
            or System.ComponentModel.Win32Exception)
        {
            return new FileUploadSmokeResult(
                StoredByteEqual: false,
                TraversalConfined: false,
                BrowserMultipartStored: false,
                OversizeRejected: false,
                InsufficientStorageRejected: false,
                ConcurrentBusyRejected: false,
                IncomingHidden: false,
                StalePartCleaned: false,
                Error: ex.Message);
        }
    }

    private static DiscoveryDiagnosisSmokeResult RunDiscoveryDiagnosisSmoke(ReceiverDiagnosticsSnapshot snapshot)
    {
        return new DiscoveryDiagnosisSmokeResult(
            FindingCount: snapshot.DiscoveryFindings.Count,
            StoppedRtspBlocker: snapshot.DiscoveryFindings.Any(static finding =>
                finding.Id == "rtsp_not_running"
                && finding.Severity == DiscoveryFindingSeverity.Blocker),
            FirewallFixAction: snapshot.DiscoveryFindings.Any(static finding =>
                string.Equals(finding.FixAction, DiscoveryDiagnosis.ApplyFirewallRuleFixAction, StringComparison.Ordinal)));
    }

    private static ReceiverUiStateSmokeResult RunReceiverUiStateSmoke()
    {
        var idle = ReceiverUiState.Project(ReceiverHostState.Stopped, NowPlayingState.Empty, null, null);
        var waiting = ReceiverUiState.Project(ReceiverHostState.Running, NowPlayingState.Empty, IPAddress.Loopback, null);
        var playingState = NowPlayingState.Empty.WithMetadata(
            new NowPlayingMetadata("Song", "Artist", "Album", null, null),
            DateTimeOffset.UtcNow);
        var playing = ReceiverUiState.Project(ReceiverHostState.Running, playingState, IPAddress.Loopback, null);
        var fault = ReceiverUiState.Project(ReceiverHostState.Faulted, NowPlayingState.Empty, null, "boom");
        var longState = NowPlayingState.Empty.WithMetadata(
            new NowPlayingMetadata(new string('x', 100), "Artist", null, null, null),
            DateTimeOffset.UtcNow);
        var trimmed = ReceiverUiState.Project(ReceiverHostState.Running, longState, IPAddress.Loopback, null);

        return new ReceiverUiStateSmokeResult(
            Idle: idle.VisualState == ReceiverUiVisualState.Idle
                && idle.StatusText.Contains("stopped", StringComparison.OrdinalIgnoreCase),
            Waiting: waiting.VisualState == ReceiverUiVisualState.Waiting
                && waiting.NotifyText.Contains("waiting", StringComparison.OrdinalIgnoreCase),
            Playing: playing.VisualState == ReceiverUiVisualState.Playing
                && playing.NowPlayingText.Contains("Song - Artist", StringComparison.Ordinal),
            Fault: fault.VisualState == ReceiverUiVisualState.Fault
                && fault.StatusText.Contains("boom", StringComparison.Ordinal),
            NotifyTrimmed: trimmed.NotifyText.Length <= 63);
    }

    private static SystemMediaProjectionSmokeResult RunSystemMediaProjectionSmoke()
    {
        var now = DateTimeOffset.UtcNow;
        byte[] artwork = [1, 2, 3];
        var playingState = NowPlayingState.Empty
            .WithMetadata(new NowPlayingMetadata("Song", "Artist", "Album", null, null), now)
            .WithProgress(new NowPlayingProgress(0, 44_100, 88_200, 44_100), now)
            .WithArtwork("image/png", artwork, now);
        var display = SystemMediaProjection.CreateDisplay(playingState);
        artwork[0] = 9;
        var displayArtworkCopy = display.GetArtworkBytesCopy();
        if (displayArtworkCopy is not null)
        {
            displayArtworkCopy[0] = 8;
        }

        var displayMatches = string.Equals(display.Title, "Song", StringComparison.Ordinal)
            && string.Equals(display.Artist, "Artist", StringComparison.Ordinal)
            && string.Equals(display.Album, "Album", StringComparison.Ordinal)
            && display.Position == TimeSpan.FromSeconds(1)
            && display.Duration == TimeSpan.FromSeconds(2)
            && string.Equals(display.ArtworkMimeType, "image/png", StringComparison.Ordinal);
        var artworkCopied = display.ArtworkBytes is [1, 2, 3]
            && displayArtworkCopy is [8, 2, 3];
        var playbackMatches = SystemMediaProjection.CreatePlaybackState(ReceiverHostState.Running, playingState) == SystemMediaPlaybackState.Playing
            && SystemMediaProjection.CreatePlaybackState(ReceiverHostState.Running, NowPlayingState.Empty) == SystemMediaPlaybackState.Stopped
            && SystemMediaProjection.CreatePlaybackState(ReceiverHostState.Stopped, playingState) == SystemMediaPlaybackState.Closed
            && SystemMediaProjection.CreatePlaybackState(ReceiverHostState.Faulted, playingState) == SystemMediaPlaybackState.Faulted;
        var commandMapping = SystemMediaProjection.ToDacpCommand(MediaTransportCommand.PlayPause) == DacpRemoteCommand.PlayPause
            && SystemMediaProjection.ToDacpCommand(MediaTransportCommand.Previous) == DacpRemoteCommand.Previous
            && SystemMediaProjection.ToDacpCommand(MediaTransportCommand.Next) == DacpRemoteCommand.Next;

        return new SystemMediaProjectionSmokeResult(displayMatches, playbackMatches, artworkCopied, commandMapping);
    }

    private static ToastNotificationGateSmokeResult RunToastNotificationGateSmoke()
    {
        var now = DateTimeOffset.UtcNow;
        var faultGate = ToastNotificationGate.CreateDefault();
        var firstFaultShown = faultGate.ShouldShow(ToastKind.ReceiverFault, now);
        var duplicateFaultSuppressed = !faultGate.ShouldShow(ToastKind.ReceiverFault, now + TimeSpan.FromSeconds(5));
        var faultAfterDebounceShown = faultGate.ShouldShow(ToastKind.ReceiverFault, now + TimeSpan.FromSeconds(31));

        var shortDisconnectSuppressed = !ToastNotificationGate.CreateDefault()
            .ShouldShow(ToastKind.UnexpectedDisconnect, now, TimeSpan.FromSeconds(9));
        var longDisconnectShown = ToastNotificationGate.CreateDefault()
            .ShouldShow(ToastKind.UnexpectedDisconnect, now, TimeSpan.FromSeconds(11));
        var defaultConnectSuppressed = !ToastNotificationGate.CreateDefault()
            .ShouldShow(ToastKind.SenderConnected, now);
        var optInConnectShown = ToastNotificationGate.CreateDefault(
                new ToastNotificationPreferences(SenderConnectedEnabled: true))
            .ShouldShow(ToastKind.SenderConnected, now);

        return new ToastNotificationGateSmokeResult(
            FaultDebounced: firstFaultShown && duplicateFaultSuppressed && faultAfterDebounceShown,
            DisconnectThreshold: shortDisconnectSuppressed && longDisconnectShown,
            ConnectOptIn: defaultConnectSuppressed && optInConnectShown);
    }

    private static NativeIntegrationSmokeResult RunNativeIntegrationSmoke()
    {
        var now = DateTimeOffset.UtcNow;
        var mediaController = new FakeSystemMediaController();
        var sentCommands = new List<DacpRemoteCommand>();
        var nativeEvents = new System.Collections.Concurrent.ConcurrentQueue<string>();
        using var commandSignaled = new ManualResetEventSlim();
        using var systemMediaCoordinator = new SystemMediaCoordinator(
            mediaController,
            command =>
            {
                sentCommands.Add(command);
                commandSignaled.Set();
                return Task.FromResult(true);
            },
            (_, eventName, _) => nativeEvents.Enqueue(eventName));

        var nowPlaying = NowPlayingState.Empty.WithMetadata(
            new NowPlayingMetadata("Native Song", "Native Artist", "Native Album", null, null),
            now);
        systemMediaCoordinator.Refresh(ReceiverHostState.Running, nowPlaying);
        var mediaRefresh = mediaController.UpdateCount == 1
            && mediaController.ClearCount == 0
            && mediaController.LastPlaybackState == SystemMediaPlaybackState.Playing
            && string.Equals(mediaController.LastDisplay?.Title, "Native Song", StringComparison.Ordinal)
            && mediaController.SubscriberCount == 1;

        mediaController.RaiseCommand(MediaTransportCommand.Next);
        var mediaCommand = commandSignaled.Wait(TimeSpan.FromSeconds(2))
            && sentCommands.Count == 1
            && sentCommands[0] == DacpRemoteCommand.Next
            && SpinWait.SpinUntil(
                () => nativeEvents.Contains("windows_smtc_command_dispatched", StringComparer.Ordinal),
                TimeSpan.FromSeconds(2))
            && nativeEvents.Contains("windows_smtc_command_received", StringComparer.Ordinal);

        systemMediaCoordinator.Refresh(ReceiverHostState.Stopped, nowPlaying);
        systemMediaCoordinator.Dispose();
        var mediaClear = mediaController.ClearCount >= 2
            && mediaController.SubscriberCount == 0;

        var toastNotifier = new FakeToastNotifier();
        var toastEventsLogged = new List<string>();
        var toastCoordinator = new ToastNotificationCoordinator(
            toastNotifier,
            ToastNotificationGate.CreateDefault(new ToastNotificationPreferences(SenderConnectedEnabled: true)),
            (_, eventName, _) => toastEventsLogged.Add(eventName));
        var connectedStatus = DacpRemoteControlStatus.Empty with
        {
            HasSession = true,
            SessionUpdatedAt = now
        };
        toastCoordinator.Refresh(ReceiverHostState.Running, connectedStatus, null, now);
        toastCoordinator.Refresh(ReceiverHostState.Running, DacpRemoteControlStatus.Empty, null, now + TimeSpan.FromSeconds(11));
        toastCoordinator.Refresh(ReceiverHostState.Faulted, DacpRemoteControlStatus.Empty, "boom", now + TimeSpan.FromSeconds(12));
        toastCoordinator.Refresh(ReceiverHostState.Faulted, DacpRemoteControlStatus.Empty, "boom", now + TimeSpan.FromSeconds(13));
        var toastEvents = toastNotifier.Events.Count == 3
            && toastNotifier.Events[0].Kind == ToastKind.SenderConnected
            && toastNotifier.Events[1].Kind == ToastKind.UnexpectedDisconnect
            && toastNotifier.Events[2].Kind == ToastKind.ReceiverFault
            && !toastNotifier.Events[2].Message.Contains("boom", StringComparison.Ordinal)
            && toastNotifier.Events[2].Message.Contains("Diagnostics", StringComparison.Ordinal)
            && toastEventsLogged.Count(eventName => string.Equals(eventName, "windows_toast_submitted", StringComparison.Ordinal)) == 3;

        return new NativeIntegrationSmokeResult(mediaRefresh, mediaCommand, mediaClear, toastEvents);
    }

    private static NotificationRegistrationSmokeResult RunNotificationRegistrationSmoke(string configDirectory)
    {
        var exePath = Path.Combine(configDirectory, "WinAirReceiver.Windows.exe");
        var portableOptions = new NativeIntegrationStartupOptions(
            "WinAirReceiver",
            PortableMode: true,
            PortableReason: "--portable smoke",
            ConfigDirectory: Path.Combine(configDirectory, "portable"),
            ExePath: exePath);
        var portableAumid = new FakeProcessAumidSetter(Succeeded: true);
        var portableRegistrar = new FakeStartMenuShortcutRegistrar(Succeeded: true);
        var portableService = new NotificationRegistrationService(portableOptions, portableRegistrar, portableAumid);
        var portableStartup = portableService.TryInitializeAtStartup();
        var portableSkip = !portableStartup.NotificationsAvailable
            && portableStartup.PortableMode
            && portableAumid.CallCount == 0
            && portableRegistrar.CallCount == 0
            && portableStartup.Info?.Contains("portable", StringComparison.OrdinalIgnoreCase) == true;

        var portableManual = portableService.TryEnableByUser();
        var manualEnable = portableManual.NotificationsAvailable
            && portableAumid.CallCount == 1
            && portableRegistrar.CallCount == 1;

        var normalOptions = new NativeIntegrationStartupOptions(
            "WinAirReceiver",
            PortableMode: false,
            PortableReason: null,
            ConfigDirectory: Path.Combine(configDirectory, "normal"),
            ExePath: exePath);
        var normalAumid = new FakeProcessAumidSetter(Succeeded: true);
        var normalRegistrar = new FakeStartMenuShortcutRegistrar(Succeeded: true);
        var normalService = new NotificationRegistrationService(normalOptions, normalRegistrar, normalAumid);
        var normalStartup = normalService.TryInitializeAtStartup();
        var normalStartupSucceeded = normalStartup.NotificationsAvailable
            && normalStartup.ProcessAumidSet
            && normalStartup.StartMenuShortcutPresent
            && normalAumid.CallCount == 1
            && normalRegistrar.CallCount == 1;

        var failingService = new NotificationRegistrationService(
            normalOptions,
            new FakeStartMenuShortcutRegistrar(Succeeded: false, Error: "shortcut failed"),
            new FakeProcessAumidSetter(Succeeded: true));
        var failingState = failingService.TryInitializeAtStartup();
        var failureState = !failingState.NotificationsAvailable
            && failingState.ProcessAumidSet
            && !failingState.StartMenuShortcutPresent
            && failingState.Error?.Contains("shortcut failed", StringComparison.Ordinal) == true;

        return new NotificationRegistrationSmokeResult(
            portableSkip,
            manualEnable,
            normalStartupSucceeded,
            failureState);
    }

    private static StatusPageSmokeResult RunStatusPageSmoke(string configDirectory)
    {
        try
        {
            var smokeDirectory = Path.Combine(configDirectory, "status-page-smoke");
            Directory.CreateDirectory(smokeDirectory);
            using var logger = new WindowsStructuredLogger(smokeDirectory);
            byte[] artwork = [0x89, 0x50, 0x4e, 0x47, 0x01];
            var provider = new SmokeStatusProvider(artwork);
            var port = GetFreeTcpPort();
            var server = new HttpServer(
                IPAddress.Loopback,
                port,
                logger,
                DisabledUploadHandler.Instance,
                fileUploadEnabled: true,
                maxUploadBytes: 4096,
                statusProvider: provider,
                statusPageEnabled: true);
            using var cancellation = new CancellationTokenSource(TimeSpan.FromSeconds(10));
            var serverTask = server.RunAsync(cancellation.Token);

            try
            {
                WaitForPortAsync(port, cancellation.Token).GetAwaiter().GetResult();
                var statusResponse = SendHttpRequestAsync(
                    port,
                    Encoding.ASCII.GetBytes("GET /api/status HTTP/1.1\r\nHost: 127.0.0.1\r\n\r\n"),
                    cancellation.Token).GetAwaiter().GetResult();
                var jsonRedacted = statusResponse.Contains("HTTP/1.1 200 OK", StringComparison.Ordinal)
                    && statusResponse.Contains("\"receiverName\":\"Smoke Receiver\"", StringComparison.Ordinal)
                    && statusResponse.Contains("\"senderConnected\":true", StringComparison.Ordinal)
                    && statusResponse.Contains("\"packetsReceived\":42", StringComparison.Ordinal)
                    && statusResponse.Contains("\"bufferOccupancyFrames\":6174", StringComparison.Ordinal)
                    && !statusResponse.Contains("remoteIp", StringComparison.OrdinalIgnoreCase)
                    && !statusResponse.Contains("localAddress", StringComparison.OrdinalIgnoreCase);

                var artworkResponse = SendHttpRequestAsync(
                    port,
                    Encoding.ASCII.GetBytes("GET /api/artwork HTTP/1.1\r\nHost: 127.0.0.1\r\n\r\n"),
                    cancellation.Token).GetAwaiter().GetResult();
                var etag = ExtractHeader(artworkResponse, "ETag");
                var expectedEtag = "\"" + Convert.ToHexString(SHA256.HashData(artwork)).ToLowerInvariant() + "\"";
                var notModifiedResponse = SendHttpRequestAsync(
                    port,
                    Encoding.ASCII.GetBytes($"GET /api/artwork HTTP/1.1\r\nHost: 127.0.0.1\r\nIf-None-Match: {expectedEtag}\r\n\r\n"),
                    cancellation.Token).GetAwaiter().GetResult();
                var artworkEtag = artworkResponse.Contains("HTTP/1.1 200 OK", StringComparison.Ordinal)
                    && artworkResponse.Contains("Content-Type: image/png", StringComparison.OrdinalIgnoreCase)
                    && string.Equals(etag, expectedEtag, StringComparison.Ordinal)
                    && notModifiedResponse.Contains("HTTP/1.1 304 Not Modified", StringComparison.Ordinal);

                cancellation.Cancel();
                IgnoreExpectedShutdownAsync(serverTask).GetAwaiter().GetResult();

                var uploadOnlyPage = RunUploadOnlyPageSmoke(smokeDirectory);
                var disabledApiRejected = RunStatusDisabledApiSmoke(smokeDirectory);
                return new StatusPageSmokeResult(jsonRedacted, artworkEtag, uploadOnlyPage, disabledApiRejected, null);
            }
            finally
            {
                cancellation.Cancel();
                IgnoreExpectedShutdownAsync(serverTask).GetAwaiter().GetResult();
            }
        }
        catch (Exception ex) when (ex is IOException
            or UnauthorizedAccessException
            or InvalidOperationException
            or ArgumentException
            or SocketException
            or TimeoutException
            or System.ComponentModel.Win32Exception)
        {
            return new StatusPageSmokeResult(
                JsonRedacted: false,
                ArtworkEtag: false,
                UploadOnlyPage: false,
                DisabledApiRejected: false,
                Error: ex.Message);
        }
    }

    private static bool RunUploadOnlyPageSmoke(string smokeDirectory)
    {
        using var logger = new WindowsStructuredLogger(Path.Combine(smokeDirectory, "upload-only-log"));
        var provider = new SmokeStatusProvider([]);
        var port = GetFreeTcpPort();
        var server = new HttpServer(
            IPAddress.Loopback,
            port,
            logger,
            DisabledUploadHandler.Instance,
            fileUploadEnabled: true,
            maxUploadBytes: 4096,
            statusProvider: provider,
            statusPageEnabled: false);
        using var cancellation = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var serverTask = server.RunAsync(cancellation.Token);
        try
        {
            WaitForPortAsync(port, cancellation.Token).GetAwaiter().GetResult();
            var response = SendHttpRequestAsync(
                port,
                Encoding.ASCII.GetBytes("GET / HTTP/1.1\r\nHost: 127.0.0.1\r\n\r\n"),
                cancellation.Token).GetAwaiter().GetResult();
            return response.Contains("HTTP/1.1 200 OK", StringComparison.Ordinal)
                && response.Contains("Files are saved on this PC (Smoke Receiver). Max 4 KB.", StringComparison.Ordinal)
                && response.Contains("Status page is turned off on this receiver.", StringComparison.Ordinal);
        }
        finally
        {
            cancellation.Cancel();
            IgnoreExpectedShutdownAsync(serverTask).GetAwaiter().GetResult();
        }
    }

    private static bool RunStatusDisabledApiSmoke(string smokeDirectory)
    {
        using var logger = new WindowsStructuredLogger(Path.Combine(smokeDirectory, "disabled-api-log"));
        var port = GetFreeTcpPort();
        var server = new HttpServer(
            IPAddress.Loopback,
            port,
            logger,
            DisabledUploadHandler.Instance,
            fileUploadEnabled: false,
            statusPageEnabled: false);
        using var cancellation = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var serverTask = server.RunAsync(cancellation.Token);
        try
        {
            WaitForPortAsync(port, cancellation.Token).GetAwaiter().GetResult();
            var response = SendHttpRequestAsync(
                port,
                Encoding.ASCII.GetBytes("GET /api/status HTTP/1.1\r\nHost: 127.0.0.1\r\n\r\n"),
                cancellation.Token).GetAwaiter().GetResult();
            return response.Contains("HTTP/1.1 403 Forbidden", StringComparison.Ordinal)
                && response.Contains("Status page is turned off", StringComparison.Ordinal);
        }
        finally
        {
            cancellation.Cancel();
            IgnoreExpectedShutdownAsync(serverTask).GetAwaiter().GetResult();
        }
    }

    private static string? ExtractHeader(string response, string headerName)
    {
        foreach (var line in response.Split(["\r\n"], StringSplitOptions.None))
        {
            var separator = line.IndexOf(':');
            if (separator <= 0)
            {
                continue;
            }

            if (string.Equals(line[..separator], headerName, StringComparison.OrdinalIgnoreCase))
            {
                return line[(separator + 1)..].Trim();
            }
        }

        return null;
    }

    private static bool RunInsufficientStorageSmoke(string smokeDirectory)
    {
        var receiveRoot = Path.Combine(smokeDirectory, "insufficient-storage");
        using var logger = new WindowsStructuredLogger(Path.Combine(smokeDirectory, "insufficient-storage-log"));
        var handler = new ReceiveFolderUploadHandler(
            receiveRoot,
            logger,
            availableFreeBytesProvider: _ => ReceiveFolderUploadHandler.DefaultFreeSpaceMarginBytes);
        var port = GetFreeTcpPort();
        var server = new HttpServer(IPAddress.Loopback, port, logger, handler, fileUploadEnabled: true);
        using var cancellation = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var serverTask = server.RunAsync(cancellation.Token);
        try
        {
            WaitForPortAsync(port, cancellation.Token).GetAwaiter().GetResult();
            var response = SendHttpRequestAsync(
                port,
                Encoding.ASCII.GetBytes("PUT /upload HTTP/1.1\r\nHost: 127.0.0.1\r\nContent-Length: 1\r\n\r\nx"),
                cancellation.Token).GetAwaiter().GetResult();
            return response.Contains("HTTP/1.1 507 Insufficient Storage", StringComparison.Ordinal);
        }
        finally
        {
            cancellation.Cancel();
            IgnoreExpectedShutdownAsync(serverTask).GetAwaiter().GetResult();
        }
    }

    private static bool RunConcurrentUploadBusySmoke(int port, CancellationToken cancellationToken)
    {
        using var firstClient = new TcpClient();
        firstClient.Connect(IPAddress.Loopback, port);
        using var firstStream = firstClient.GetStream();
        var firstPrefix = Encoding.ASCII.GetBytes(
            "PUT /upload HTTP/1.1\r\n"
            + "Host: 127.0.0.1\r\n"
            + "X-Filename: slow.bin\r\n"
            + "Content-Length: 10\r\n"
            + "\r\n"
            + "1");
        firstStream.Write(firstPrefix);
        firstStream.Flush();
        Thread.Sleep(250);

        var busyResponse = SendHttpRequestAsync(
            port,
            Encoding.ASCII.GetBytes("PUT /upload HTTP/1.1\r\nHost: 127.0.0.1\r\nX-Filename: busy.bin\r\nContent-Length: 0\r\n\r\n"),
            cancellationToken).GetAwaiter().GetResult();

        var remaining = Encoding.ASCII.GetBytes("234567890");
        firstStream.Write(remaining);
        firstStream.Flush();
        _ = ReadHttpResponse(firstStream, cancellationToken);
        return busyResponse.Contains("HTTP/1.1 503 Service Unavailable", StringComparison.Ordinal);
    }

    private static int GetFreeTcpPort()
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        listener.Stop();
        return port;
    }

    private static async Task WaitForPortAsync(int port, CancellationToken cancellationToken)
    {
        for (var i = 0; i < 50; i++)
        {
            try
            {
                using var client = new TcpClient();
                await client.ConnectAsync(IPAddress.Loopback, port, cancellationToken).ConfigureAwait(false);
                return;
            }
            catch (SocketException)
            {
                await Task.Delay(50, cancellationToken).ConfigureAwait(false);
            }
        }

        throw new TimeoutException("HTTP smoke server did not start listening.");
    }

    private static async Task<string> SendHttpRequestAsync(int port, byte[] requestBytes, CancellationToken cancellationToken)
    {
        using var client = new TcpClient();
        await client.ConnectAsync(IPAddress.Loopback, port, cancellationToken).ConfigureAwait(false);
        await using var stream = client.GetStream();
        await stream.WriteAsync(requestBytes, cancellationToken).ConfigureAwait(false);
        await stream.FlushAsync(cancellationToken).ConfigureAwait(false);
        return await ReadHttpResponseAsync(stream, cancellationToken).ConfigureAwait(false);
    }

    private static string ReadHttpResponse(NetworkStream stream, CancellationToken cancellationToken)
    {
        return ReadHttpResponseAsync(stream, cancellationToken).GetAwaiter().GetResult();
    }

    private static async Task<string> ReadHttpResponseAsync(NetworkStream stream, CancellationToken cancellationToken)
    {
        using var response = new MemoryStream();
        var buffer = new byte[4096];
        while (true)
        {
            var read = await stream.ReadAsync(buffer, cancellationToken).ConfigureAwait(false);
            if (read == 0)
            {
                break;
            }

            response.Write(buffer, 0, read);
        }

        return Encoding.UTF8.GetString(response.ToArray());
    }

    private static async Task IgnoreExpectedShutdownAsync(Task serverTask)
    {
        try
        {
            await serverTask.ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
        }
        catch (SocketException)
        {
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
        bool MqttPasswordProtected,
        bool ReloadedMqttPassword,
        bool ResetClearedMqttPassword,
        bool ResetClearedPassword,
        bool ResetClearedRaopKey)
    {
        public bool Succeeded => Migrated
            && LegacyPasswordRestored
            && PlaintextRemoved
            && ProtectedPasswordWritten
            && ReloadedProtectedPassword
            && MqttPasswordProtected
            && ReloadedMqttPassword
            && ResetClearedMqttPassword
            && ResetClearedPassword
            && ResetClearedRaopKey;
    }

    private sealed record SettingsValidationSmokeResult(
        int ReceiverNameBytes,
        bool InvalidPortDefaulted,
        bool LowPortPreserved,
        int WarningCount,
        bool InvalidFilePreserved)
    {
        public bool Succeeded => ReceiverNameBytes <= 63
            && InvalidPortDefaulted
            && LowPortPreserved
            && WarningCount >= 3
            && InvalidFilePreserved;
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

    private sealed record FatalErrorSmokeResult(
        string? Path,
        bool Redacted,
        bool HasStructure,
        string? Error)
    {
        public bool Succeeded => Redacted
            && HasStructure
            && string.IsNullOrWhiteSpace(Error);
    }

    private sealed record VersionStampSmokeResult(
        string AssemblyVersion,
        string FileVersion,
        string InformationalVersion,
        bool AssemblyVersionMatchesMajorMinor,
        bool FileVersionChecked,
        bool FileVersionStamped)
    {
        public bool Succeeded => AssemblyVersionMatchesMajorMinor
            && !string.IsNullOrWhiteSpace(InformationalVersion)
            && !string.Equals(AssemblyVersion, "1.0.0.0", StringComparison.Ordinal)
            && FileVersionStamped;
    }

    private sealed record FileUploadSmokeResult(
        bool StoredByteEqual,
        bool TraversalConfined,
        bool BrowserMultipartStored,
        bool OversizeRejected,
        bool InsufficientStorageRejected,
        bool ConcurrentBusyRejected,
        bool IncomingHidden,
        bool StalePartCleaned,
        string? Error)
    {
        public bool Succeeded => StoredByteEqual
            && TraversalConfined
            && BrowserMultipartStored
            && OversizeRejected
            && InsufficientStorageRejected
            && ConcurrentBusyRejected
            && IncomingHidden
            && StalePartCleaned
            && string.IsNullOrWhiteSpace(Error);
    }

    private sealed record StatusPageSmokeResult(
        bool JsonRedacted,
        bool ArtworkEtag,
        bool UploadOnlyPage,
        bool DisabledApiRejected,
        string? Error)
    {
        public bool Succeeded => JsonRedacted
            && ArtworkEtag
            && UploadOnlyPage
            && DisabledApiRejected
            && string.IsNullOrWhiteSpace(Error);
    }

    private sealed record ReceiverUiStateSmokeResult(
        bool Idle,
        bool Waiting,
        bool Playing,
        bool Fault,
        bool NotifyTrimmed)
    {
        public bool Succeeded => Idle && Waiting && Playing && Fault && NotifyTrimmed;
    }

    private sealed record SystemMediaProjectionSmokeResult(
        bool Display,
        bool Playback,
        bool ArtworkCopied,
        bool CommandMapping)
    {
        public bool Succeeded => Display && Playback && ArtworkCopied && CommandMapping;
    }

    private sealed record ToastNotificationGateSmokeResult(
        bool FaultDebounced,
        bool DisconnectThreshold,
        bool ConnectOptIn)
    {
        public bool Succeeded => FaultDebounced && DisconnectThreshold && ConnectOptIn;
    }

    private sealed record NativeIntegrationSmokeResult(
        bool MediaRefresh,
        bool MediaCommand,
        bool MediaClear,
        bool ToastEvents)
    {
        public bool Succeeded => MediaRefresh && MediaCommand && MediaClear && ToastEvents;
    }

    private sealed record NotificationRegistrationSmokeResult(
        bool PortableSkip,
        bool ManualEnable,
        bool NormalStartup,
        bool FailureState)
    {
        public bool Succeeded => PortableSkip && ManualEnable && NormalStartup && FailureState;
    }

    private sealed record DiscoveryDiagnosisSmokeResult(
        int FindingCount,
        bool StoppedRtspBlocker,
        bool FirewallFixAction)
    {
        public bool Succeeded => FindingCount >= 6 && StoppedRtspBlocker;
    }

    private sealed class SmokeStatusProvider(byte[] artworkBytes) : ILocalWebStatusProvider
    {
        public LocalWebStatusSnapshot GetStatusSnapshot()
        {
            return new LocalWebStatusSnapshot(
                Running: true,
                Faulted: false,
                FaultCategory: null,
                ReceiverName: "Smoke Receiver",
                SenderConnected: true,
                NowPlaying: new LocalWebNowPlayingSnapshot(
                    "Smoke Song",
                    "Smoke Artist",
                    "Smoke Album",
                    DurationSeconds: 180,
                    PositionSeconds: 45,
                    HasArtwork: artworkBytes.Length > 0),
                Volume: new LocalWebVolumeSnapshot(-9.5, false),
                Upload: new LocalWebUploadSnapshot(Enabled: true, MaxBytes: 4096),
                PipelineMetrics: new PipelineMetricsSnapshot(
                    DateTimeOffset.UnixEpoch,
                    PacketsReceived: 42,
                    PacketsLost: 2,
                    JitterMilliseconds: 1.25,
                    BufferOccupancyFrames: 6174,
                    DecodeErrors: 3,
                    Underruns: 4));
        }

        public LocalWebArtworkSnapshot? GetArtworkSnapshot()
        {
            return artworkBytes.Length == 0
                ? null
                : new LocalWebArtworkSnapshot(artworkBytes, "image/png");
        }
    }

    private sealed class FakeSystemMediaController : ISystemMediaController
    {
        private EventHandler<MediaTransportCommand>? commandRequested;

        public int UpdateCount { get; private set; }

        public int ClearCount { get; private set; }

        public int SubscriberCount { get; private set; }

        public NowPlayingDisplay? LastDisplay { get; private set; }

        public SystemMediaPlaybackState? LastPlaybackState { get; private set; }

        public event EventHandler<MediaTransportCommand>? CommandRequested
        {
            add
            {
                commandRequested += value;
                SubscriberCount++;
            }

            remove
            {
                commandRequested -= value;
                SubscriberCount--;
            }
        }

        public void UpdateNowPlaying(NowPlayingDisplay display, SystemMediaPlaybackState playbackState)
        {
            UpdateCount++;
            LastDisplay = display;
            LastPlaybackState = playbackState;
        }

        public void Clear()
        {
            ClearCount++;
            LastDisplay = null;
            LastPlaybackState = SystemMediaPlaybackState.Closed;
        }

        public void RaiseCommand(MediaTransportCommand command)
        {
            commandRequested?.Invoke(this, command);
        }
    }

    private sealed class FakeToastNotifier : IToastNotifier
    {
        public List<ToastEvent> Events { get; } = [];

        public bool Show(ToastKind kind, string title, string message)
        {
            Events.Add(new ToastEvent(kind, title, message));
            return true;
        }
    }

    private sealed record ToastEvent(ToastKind Kind, string Title, string Message);

    private sealed class FakeProcessAumidSetter(bool Succeeded, string? Error = null) : IProcessAumidSetter
    {
        public int CallCount { get; private set; }

        public bool TrySet(string appUserModelId, out string? error)
        {
            CallCount++;
            error = Error;
            return Succeeded;
        }
    }

    private sealed class FakeStartMenuShortcutRegistrar(bool Succeeded, string? Error = null) : IStartMenuShortcutRegistrar
    {
        public int CallCount { get; private set; }

        public ShortcutRegistrationResult EnsureShortcut(string appUserModelId, string exePath)
        {
            CallCount++;
            return new ShortcutRegistrationResult(Succeeded, Succeeded ? exePath + ".lnk" : null, Error);
        }
    }
}
