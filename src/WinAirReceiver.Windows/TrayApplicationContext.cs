// SPDX-License-Identifier: GPL-3.0-or-later

using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using WinAirReceiver.Audio;
using WinAirReceiver.Control;
using WinAirReceiver.Diagnostics;
using WinAirReceiver.Network;
using WinAirReceiver.Sender;
using WinAirReceiver.Windows.FileReceive;
using WinAirReceiver.Playback;

namespace WinAirReceiver.Windows;

internal sealed class TrayApplicationContext : ApplicationContext
{
    private static readonly TimeSpan ActivePlaybackRecoveryWindow = TimeSpan.FromSeconds(2);
    private static readonly TimeSpan ActivePlaybackRecoveryRecheckDelay = TimeSpan.FromSeconds(5);

    private readonly SynchronizationContext uiContext;
    private readonly WindowsReceiverSettingsStore settingsStore;
    private readonly ReceiverHost receiverHost;
    private readonly NetworkChangeRecoveryService networkChangeRecovery;
    private readonly NotificationRegistrationService notificationRegistration;
    private readonly SystemMediaCoordinator systemMediaCoordinator;
    private readonly NativeMediaWindow? nativeMediaWindow;
    private readonly ToastNotificationCoordinator toastNotificationCoordinator;
    private readonly SenderCoordinator senderCoordinator;
    private readonly RaopSenderTargetBrowser senderTargetBrowser = new();
    private readonly MqttEventBridge mqttEventBridge;
    private readonly NotifyIcon notifyIcon;
    private readonly ToolStripMenuItem statusItem;
    private readonly ToolStripMenuItem nowPlayingItem;
    private readonly ToolStripMenuItem startItem;
    private readonly ToolStripMenuItem stopItem;
    private readonly ToolStripMenuItem remoteControlItem;
    private readonly ToolStripMenuItem remotePlayPauseItem;
    private readonly ToolStripMenuItem remotePreviousItem;
    private readonly ToolStripMenuItem remoteNextItem;
    private readonly ToolStripMenuItem castSystemAudioItem;
    private readonly ToolStripMenuItem stopCastingItem;
    private readonly ToolStripMenuItem receiverNameItem;
    private readonly ToolStripMenuItem airPlayPasswordItem;
    private readonly ToolStripMenuItem clearAirPlayPasswordItem;
    private readonly ToolStripMenuItem audioOutputDeviceItem;
    private readonly ToolStripMenuItem diagnosticsItem;
    private readonly ToolStripMenuItem openDataFolderItem;
    private readonly ToolStripMenuItem openLogFileItem;
    private readonly ToolStripMenuItem selectRaopKeyItem;
    private readonly ToolStripMenuItem localWebServiceItem;
    private readonly ToolStripMenuItem fileUploadItem;
    private readonly ToolStripMenuItem statusPageItem;
    private readonly ToolStripMenuItem enableNotificationsItem;
    private readonly ToolStripMenuItem receiveFolderItem;
    private readonly ToolStripMenuItem mqttSettingsItem;
    private readonly Func<string?> crashDiagnosticsExporter;
    private WindowsReceiverSettings settings;
    private DiagnosticsForm? diagnosticsForm;
    private NowPlayingForm? nowPlayingForm;
    private Icon? renderedTrayIcon;
    private ReceiverUiVisualState? renderedTrayIconState;
    private int nowPlayingRefreshPending;
    private int networkRecoveryRestarting;
    private int networkRecoveryPending;
    private int networkRecoveryActivePlaybackRecheckPending;
    private bool receiverStartRequested;
    private bool exiting;

    public TrayApplicationContext(
        string? configDirectory = null,
        NativeIntegrationStartupOptions? nativeIntegrationOptions = null)
    {
        uiContext = SynchronizationContext.Current ?? new WindowsFormsSynchronizationContext();
        var hasCommandLineConfigDirectory = !string.IsNullOrWhiteSpace(configDirectory);
        settingsStore = hasCommandLineConfigDirectory
            ? new WindowsReceiverSettingsStore(Path.Combine(configDirectory!, "settings.json"))
            : new WindowsReceiverSettingsStore();
        var loadResult = settingsStore.LoadOrCreate();
        settings = hasCommandLineConfigDirectory
            ? settingsStore.Save(loadResult.Settings with { ConfigDirectory = configDirectory! })
            : loadResult.Settings;

        receiverHost = new ReceiverHost();
        receiverHost.StateChanged += ReceiverHostStateChanged;
        receiverHost.NowPlayingChanged += ReceiverHostNowPlayingChanged;
        receiverHost.RemoteControlChanged += ReceiverHostRemoteControlChanged;
        senderCoordinator = new SenderCoordinator();
        senderCoordinator.StatusChanged += SenderCoordinatorStatusChanged;
        mqttEventBridge = new MqttEventBridge();
        var nativeOptions = nativeIntegrationOptions
            ?? NativeIntegrationStartupOptions.Create(configDirectory, explicitPortable: false);
        notificationRegistration = new NotificationRegistrationService(
            nativeOptions,
            new ShellStartMenuShortcutRegistrar());
        _ = notificationRegistration.TryInitializeAtStartup();
        var mediaWindow = new NativeMediaWindow();
        if (WindowsSystemMediaController.TryCreate(
                mediaWindow.WindowHandle,
                (eventName, exception) => LogNativeMediaFailure(LogStages.Smtc, eventName, exception),
                (level, eventName, details) => TryLogEvent(level, LogStages.Smtc, eventName, details),
                out var mediaController,
                out var mediaError))
        {
            nativeMediaWindow = mediaWindow;
        }
        else
        {
            mediaWindow.Dispose();
            TryLogStartupEvent("warning", "windows_smtc_unavailable", new Dictionary<string, object?>
            {
                ["message"] = mediaError
            });
        }

        systemMediaCoordinator = new SystemMediaCoordinator(
            mediaController,
            SendSystemMediaRemoteCommandAsync,
            (level, eventName, details) => TryLogEvent(level, LogStages.Smtc, eventName, details));
        toastNotificationCoordinator = new ToastNotificationCoordinator(
            new WindowsToastNotifier(
                nativeOptions.AppUserModelId,
                () => notificationRegistration.State.NotificationsAvailable,
                exception => LogNativeMediaFailure(LogStages.Toast, "windows_toast_failed", exception)),
            ToastNotificationGate.CreateDefault(CreateNotificationPreferences(settings)),
            (level, eventName, details) => TryLogEvent(level, LogStages.Toast, eventName, details));
        crashDiagnosticsExporter = ExportCrashDiagnostics;
        FatalErrorReporter.SetDiagnosticsExporter(crashDiagnosticsExporter);
        networkChangeRecovery = new NetworkChangeRecoveryService();
        networkChangeRecovery.RecoveryRequested += NetworkChangeRecoveryRequested;

        statusItem = new ToolStripMenuItem { Enabled = false };
        nowPlayingItem = new ToolStripMenuItem("Now Playing...", null, (_, _) => ToggleNowPlayingWindow());
        startItem = new ToolStripMenuItem("Start receiver", null, async (_, _) => await StartReceiverAsync().ConfigureAwait(true));
        stopItem = new ToolStripMenuItem("Stop receiver", null, async (_, _) => await StopReceiverAsync().ConfigureAwait(true));
        remoteControlItem = new ToolStripMenuItem("Remote control");
        remotePlayPauseItem = new ToolStripMenuItem("Play/Pause", null, async (_, _) => await SendRemoteCommandAsync(DacpRemoteCommand.PlayPause).ConfigureAwait(true));
        remotePreviousItem = new ToolStripMenuItem("Previous", null, async (_, _) => await SendRemoteCommandAsync(DacpRemoteCommand.Previous).ConfigureAwait(true));
        remoteNextItem = new ToolStripMenuItem("Next", null, async (_, _) => await SendRemoteCommandAsync(DacpRemoteCommand.Next).ConfigureAwait(true));
        remoteControlItem.DropDownItems.Add(remotePlayPauseItem);
        remoteControlItem.DropDownItems.Add(remotePreviousItem);
        remoteControlItem.DropDownItems.Add(remoteNextItem);
        castSystemAudioItem = new ToolStripMenuItem("Cast system audio to (experimental)");
        castSystemAudioItem.DropDownOpening += async (_, _) => await RefreshSenderTargetsAsync().ConfigureAwait(true);
        stopCastingItem = new ToolStripMenuItem("Stop casting", null, async (_, _) => await StopCastingAsync().ConfigureAwait(true));
        receiverNameItem = new ToolStripMenuItem("Receiver name...", null, async (_, _) => await SetReceiverNameAsync().ConfigureAwait(true));
        airPlayPasswordItem = new ToolStripMenuItem("Set AirPlay password...", null, async (_, _) => await SetAirPlayPasswordAsync().ConfigureAwait(true));
        clearAirPlayPasswordItem = new ToolStripMenuItem("Clear AirPlay password", null, async (_, _) => await ClearAirPlayPasswordAsync().ConfigureAwait(true));
        audioOutputDeviceItem = new ToolStripMenuItem("Output device");
        audioOutputDeviceItem.DropDownOpening += (_, _) => RefreshAudioOutputDeviceMenu();
        diagnosticsItem = new ToolStripMenuItem("Diagnostics...", null, (_, _) => ShowDiagnostics());
        openDataFolderItem = new ToolStripMenuItem("Open data folder", null, (_, _) => OpenPath(settings.ConfigDirectory));
        openLogFileItem = new ToolStripMenuItem("Open current log", null, (_, _) => OpenCurrentLog());
        selectRaopKeyItem = new ToolStripMenuItem("Select RAOP key file...", null, async (_, _) => await SelectRaopKeyFileAsync().ConfigureAwait(true));
        localWebServiceItem = new ToolStripMenuItem("Enable local web service", null, async (_, _) => await ToggleLocalWebServiceAsync().ConfigureAwait(true));
        fileUploadItem = new ToolStripMenuItem("Enable file upload", null, async (_, _) => await ToggleFileUploadAsync().ConfigureAwait(true));
        statusPageItem = new ToolStripMenuItem("Enable status page", null, async (_, _) => await ToggleStatusPageAsync().ConfigureAwait(true));
        enableNotificationsItem = new ToolStripMenuItem("Enable notifications", null, (_, _) => EnableNotifications());
        receiveFolderItem = new ToolStripMenuItem("Receive folder...", null, async (_, _) => await ChangeReceiveFolderAsync().ConfigureAwait(true));
        mqttSettingsItem = new ToolStripMenuItem("MQTT events...", null, async (_, _) => await ConfigureMqttByUserAsync().ConfigureAwait(true));

        var changeDataFolderItem = new ToolStripMenuItem("Change data folder...", null, async (_, _) => await ChangeDataFolderAsync().ConfigureAwait(true));
        var resetSettingsItem = new ToolStripMenuItem("Reset settings...", null, async (_, _) => await ResetSettingsAsync().ConfigureAwait(true));
        var exitItem = new ToolStripMenuItem("Exit", null, async (_, _) => await ExitAsync().ConfigureAwait(true));

        var menu = new ContextMenuStrip();
        menu.Items.Add(statusItem);
        menu.Items.Add(nowPlayingItem);
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(startItem);
        menu.Items.Add(stopItem);
        menu.Items.Add(remoteControlItem);
        menu.Items.Add(castSystemAudioItem);
        menu.Items.Add(stopCastingItem);
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(receiverNameItem);
        menu.Items.Add(airPlayPasswordItem);
        menu.Items.Add(clearAirPlayPasswordItem);
        menu.Items.Add(audioOutputDeviceItem);
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(localWebServiceItem);
        menu.Items.Add(fileUploadItem);
        menu.Items.Add(statusPageItem);
        menu.Items.Add(enableNotificationsItem);
        menu.Items.Add(receiveFolderItem);
        menu.Items.Add(mqttSettingsItem);
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(diagnosticsItem);
        menu.Items.Add(openDataFolderItem);
        menu.Items.Add(openLogFileItem);
        menu.Items.Add(changeDataFolderItem);
        menu.Items.Add(selectRaopKeyItem);
        menu.Items.Add(resetSettingsItem);
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(exitItem);

        notifyIcon = new NotifyIcon
        {
            ContextMenuStrip = menu,
            Icon = SystemIcons.Application,
            Text = "WinAirReceiver",
            Visible = true
        };
        notifyIcon.DoubleClick += (_, _) => ToggleNowPlayingWindow();

        UpdateMenu();

        if (loadResult.Created && !hasCommandLineConfigDirectory)
        {
            PromptForInitialDataFolder();
        }

        if (settings.ValidationWarnings.Count > 0)
        {
            ShowError(
                "WinAirReceiver settings need attention.",
                string.Join(Environment.NewLine, settings.ValidationWarnings));
        }

        _ = ConfigureMqttAtStartupAsync();

        if (settings.StartReceiverOnLaunch)
        {
            _ = StartReceiverOnLaunchAsync();
        }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            notifyIcon.Visible = false;
            networkChangeRecovery.Dispose();
            systemMediaCoordinator.Dispose();
            nativeMediaWindow?.Dispose();
            senderCoordinator.StatusChanged -= SenderCoordinatorStatusChanged;
            notifyIcon.Dispose();
            renderedTrayIcon?.Dispose();
            nowPlayingForm?.CloseForExit();
            nowPlayingForm?.Dispose();
            diagnosticsForm?.Dispose();
            senderCoordinator.DisposeAsync().AsTask().GetAwaiter().GetResult();
            mqttEventBridge.DisposeAsync().AsTask().GetAwaiter().GetResult();
            receiverHost.Dispose();
            FatalErrorReporter.SetDiagnosticsExporter(null);
        }

        base.Dispose(disposing);
    }

    private async Task StartReceiverAsync()
    {
        receiverStartRequested = true;
        await receiverHost.StartAsync(settings.ToReceiverOptions()).ConfigureAwait(true);
        if (receiverHost.State == ReceiverHostState.Faulted && !string.IsNullOrWhiteSpace(receiverHost.LastError))
        {
            ShowError("WinAirReceiver could not start.", receiverHost.LastError);
        }
    }

    private async Task StartReceiverOnLaunchAsync()
    {
        try
        {
            await StartReceiverAsync().ConfigureAwait(true);
        }
        catch (Exception ex) when (ex is IOException
            or UnauthorizedAccessException
            or InvalidOperationException
            or ArgumentException
            or System.ComponentModel.Win32Exception)
        {
            FatalErrorReporter.Report(ex, "startup");
        }
    }

    private async Task StopReceiverAsync()
    {
        receiverStartRequested = false;
        await receiverHost.StopAsync().ConfigureAwait(true);
    }

    private async Task SendRemoteCommandAsync(DacpRemoteCommand command)
    {
        using var cancellation = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        var result = await receiverHost.SendRemoteCommandAsync(command, cancellation.Token).ConfigureAwait(true);
        if (!result.Succeeded)
        {
            ShowError("Remote control command failed.", result.Error ?? "The DACP sender did not accept the command.");
        }
    }

    private async Task<bool> SendSystemMediaRemoteCommandAsync(DacpRemoteCommand command)
    {
        using var cancellation = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        var result = await receiverHost.SendRemoteCommandAsync(command, cancellation.Token).ConfigureAwait(false);
        return result.Succeeded;
    }

    private async Task RefreshSenderTargetsAsync()
    {
        castSystemAudioItem.DropDownItems.Clear();
        castSystemAudioItem.DropDownItems.Add(new ToolStripMenuItem("Searching...") { Enabled = false });

        try
        {
            var localAddress = GetSenderDiscoveryAddress();
            if (localAddress is null)
            {
                SetSenderTargetMessage("No private IPv4 interface is available.");
                return;
            }

            using var cancellation = new CancellationTokenSource(TimeSpan.FromSeconds(3));
            var targets = await senderTargetBrowser.DiscoverAsync(localAddress, cancellation.Token).ConfigureAwait(true);
            var visibleTargets = targets
                .Where(target => !IsOwnReceiverTarget(target))
                .ToArray();
            castSystemAudioItem.DropDownItems.Clear();
            if (visibleTargets.Length == 0)
            {
                SetSenderTargetMessage("No RAOP targets found.");
                return;
            }

            foreach (var target in visibleTargets)
            {
                var item = new ToolStripMenuItem($"{target.DisplayName} ({target.Address})");
                var unencryptedItem = new ToolStripMenuItem("Unencrypted");
                unencryptedItem.Click += async (_, _) => await StartCastingAsync(target, encrypted: false).ConfigureAwait(true);
                var supportsEncryption = target.Txt.TryGetValue("et", out var encryptionTypes)
                    && encryptionTypes.Split(',', StringSplitOptions.TrimEntries).Contains("1", StringComparer.Ordinal);
                var encryptedItem = new ToolStripMenuItem("Encrypted") { Enabled = supportsEncryption };
                encryptedItem.Click += async (_, _) => await StartCastingAsync(target, encrypted: true).ConfigureAwait(true);
                item.DropDownItems.Add(unencryptedItem);
                item.DropDownItems.Add(encryptedItem);
                castSystemAudioItem.DropDownItems.Add(item);
            }
        }
        catch (Exception ex) when (ex is SocketException or InvalidOperationException or ArgumentException or ObjectDisposedException)
        {
            SetSenderTargetMessage($"Discovery failed: {ex.Message}");
        }
    }

    private async Task StartCastingAsync(RaopDiscoveredTarget target, bool encrypted)
    {
        try
        {
            using var cancellation = new CancellationTokenSource(TimeSpan.FromSeconds(10));
            await senderCoordinator.StartAsync(target, settings.ConfigDirectory, encrypted, cancellation.Token).ConfigureAwait(true);
            UpdateMenu();
        }
        catch (Exception ex) when (ex is IOException
            or SocketException
            or InvalidOperationException
            or ArgumentException
            or OperationCanceledException)
        {
            ShowError("Could not start casting system audio.", ex.Message);
        }
    }

    private async Task StopCastingAsync()
    {
        await senderCoordinator.StopAsync().ConfigureAwait(true);
        UpdateMenu();
    }

    private async Task ConfigureMqttByUserAsync()
    {
        using var dialog = new MqttSettingsDialog(settings);
        if (dialog.ShowDialog() != DialogResult.OK)
        {
            return;
        }

        settings = settingsStore.Save(dialog.ApplyTo(settings));
        await ConfigureMqttAsync(showErrors: true).ConfigureAwait(true);
        diagnosticsForm?.RefreshSnapshot();
        UpdateMenu();
    }

    private async Task ConfigureMqttAtStartupAsync()
    {
        try
        {
            await ConfigureMqttAsync(showErrors: false).ConfigureAwait(true);
        }
        catch (Exception ex) when (ex is IOException or InvalidOperationException or ArgumentException or UnauthorizedAccessException)
        {
            FatalErrorReporter.Report(ex, "mqtt_startup");
        }
    }

    private async Task ConfigureMqttAsync(bool showErrors)
    {
        try
        {
            await mqttEventBridge.ConfigureAsync(settings).ConfigureAwait(true);
            mqttEventBridge.PublishState(receiverHost.State, receiverHost.RemoteControlStatus);
            mqttEventBridge.PublishNowPlaying(receiverHost.NowPlaying);
        }
        catch (Exception ex) when (ex is IOException or InvalidOperationException or ArgumentException or UnauthorizedAccessException)
        {
            if (showErrors)
            {
                ShowError("MQTT settings could not be applied.", ex.Message);
            }
            else
            {
                throw;
            }
        }
    }

    private IPAddress? GetSenderDiscoveryAddress()
    {
        if (receiverHost.LocalAddress is { AddressFamily: System.Net.Sockets.AddressFamily.InterNetwork } runningAddress)
        {
            return runningAddress;
        }

        var selection = NetworkInterfaceSelector.GetSelection(settings.InterfaceAddress);
        return selection.AdvertisedCandidates
            .Select(static candidate => candidate.Address)
            .FirstOrDefault(static address => address.AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork);
    }

    private bool IsOwnReceiverTarget(RaopDiscoveredTarget target)
    {
        return receiverHost.State == ReceiverHostState.Running
            && target.RtspPort == settings.RtspPort
            && receiverHost.LocalAddress?.Equals(target.Address) == true;
    }

    private void SetSenderTargetMessage(string message)
    {
        castSystemAudioItem.DropDownItems.Clear();
        castSystemAudioItem.DropDownItems.Add(new ToolStripMenuItem(message) { Enabled = false });
    }

    private async Task SetReceiverNameAsync()
    {
        using var dialog = new TextInputDialog("Receiver name", "Receiver name:", settings.ReceiverName);
        if (dialog.ShowDialog() != DialogResult.OK)
        {
            return;
        }

        var receiverName = string.IsNullOrWhiteSpace(dialog.Value)
            ? ReceiverDefaults.DefaultReceiverName
            : dialog.Value;
        if (string.Equals(settings.ReceiverName, receiverName, StringComparison.Ordinal))
        {
            return;
        }

        settings = settings with { ReceiverName = receiverName };
        settingsStore.Save(settings);
        await ConfigureMqttAsync(showErrors: false).ConfigureAwait(true);
        await RestartReceiverIfNeededAsync().ConfigureAwait(true);
        UpdateMenu();
    }

    private async Task SetAirPlayPasswordAsync()
    {
        using var dialog = new TextInputDialog(
            "AirPlay password",
            "AirPlay password:",
            string.Empty,
            useSystemPasswordChar: true,
            trimValue: false);
        if (dialog.ShowDialog() != DialogResult.OK)
        {
            return;
        }

        var password = dialog.Value.Trim();
        if (string.IsNullOrWhiteSpace(password))
        {
            ShowError("AirPlay password not changed.", "Enter a non-empty password, or use Clear AirPlay password.");
            return;
        }

        if (string.Equals(settings.AirPlayPassword, password, StringComparison.Ordinal))
        {
            return;
        }

        settings = settings with { AirPlayPassword = password };
        settingsStore.Save(settings);
        await RestartReceiverIfNeededAsync().ConfigureAwait(true);
        UpdateMenu();
    }

    private async Task ClearAirPlayPasswordAsync()
    {
        if (string.IsNullOrWhiteSpace(settings.AirPlayPassword))
        {
            return;
        }

        var result = MessageBox.Show(
            "Clear the AirPlay password and allow clients to connect without a password?",
            "WinAirReceiver",
            MessageBoxButtons.YesNo,
            MessageBoxIcon.Question,
            MessageBoxDefaultButton.Button2);
        if (result != DialogResult.Yes)
        {
            return;
        }

        settings = settings with { AirPlayPassword = null };
        settingsStore.Save(settings);
        await RestartReceiverIfNeededAsync().ConfigureAwait(true);
        UpdateMenu();
    }

    private async Task ChangeDataFolderAsync()
    {
        using var dialog = CreateDataFolderDialog();
        if (dialog.ShowDialog() != DialogResult.OK)
        {
            return;
        }

        settings = settings with { ConfigDirectory = dialog.SelectedPath };
        settingsStore.Save(settings);
        await ConfigureMqttAsync(showErrors: false).ConfigureAwait(true);
        await RestartReceiverIfNeededAsync().ConfigureAwait(true);
        UpdateMenu();
    }

    private async Task SelectRaopKeyFileAsync()
    {
        using var dialog = new OpenFileDialog
        {
            CheckFileExists = true,
            Filter = "RAOP key files (*.b64)|*.b64|All files (*.*)|*.*",
            Title = "Select local RAOP key file"
        };

        if (!string.IsNullOrWhiteSpace(settings.RaopKeyFile))
        {
            dialog.FileName = settings.RaopKeyFile;
        }

        if (dialog.ShowDialog() != DialogResult.OK)
        {
            return;
        }

        settings = settings with { RaopKeyFile = dialog.FileName };
        settingsStore.Save(settings);
        await RestartReceiverIfNeededAsync().ConfigureAwait(true);
        UpdateMenu();
    }

    private async Task ToggleLocalWebServiceAsync()
    {
        settings = settings with { LocalWebServiceEnabled = !settings.LocalWebServiceEnabled };
        settings = settingsStore.Save(settings);
        await RestartReceiverIfNeededAsync().ConfigureAwait(true);
        UpdateMenu();
        ShowCloudSyncWarningIfNeeded();
    }

    private async Task ToggleFileUploadAsync()
    {
        if (!settings.LocalWebServiceEnabled)
        {
            ShowInfo("File upload not changed.", "Enable the local web service before turning on file upload.");
            return;
        }

        settings = settings with { FileUploadEnabled = !settings.FileUploadEnabled };
        settings = settingsStore.Save(settings);
        await RestartReceiverIfNeededAsync().ConfigureAwait(true);
        UpdateMenu();
        ShowCloudSyncWarningIfNeeded();
    }

    private async Task ToggleStatusPageAsync()
    {
        if (!settings.LocalWebServiceEnabled)
        {
            ShowInfo("Status page not changed.", "Enable the local web service before turning on the status page.");
            return;
        }

        settings = settings with { StatusPageEnabled = !settings.StatusPageEnabled };
        settings = settingsStore.Save(settings);
        await RestartReceiverIfNeededAsync().ConfigureAwait(true);
        UpdateMenu();
    }

    private async Task ChangeReceiveFolderAsync()
    {
        using var dialog = new FolderBrowserDialog
        {
            Description = "Select where WinAirReceiver saves received files.",
            SelectedPath = settings.ReceiveFolder,
            UseDescriptionForTitle = true
        };

        if (dialog.ShowDialog() != DialogResult.OK)
        {
            return;
        }

        try
        {
            ReceiveFolderUploadHandler.ValidateReceiveRoot(dialog.SelectedPath);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException or ArgumentException)
        {
            ShowError("Receive folder not changed.", ex.Message);
            return;
        }

        settings = settings with { ReceiveFolder = dialog.SelectedPath };
        settings = settingsStore.Save(settings);
        await RestartReceiverIfNeededAsync().ConfigureAwait(true);
        UpdateMenu();
        ShowCloudSyncWarningIfNeeded();
    }

    private async Task ResetSettingsAsync()
    {
        var result = MessageBox.Show(
            "Reset WinAirReceiver settings to defaults? This keeps the current data folder and existing logs, but clears the receiver name, AirPlay password, output-device selection, and selected RAOP key path.",
            "WinAirReceiver",
            MessageBoxButtons.YesNo,
            MessageBoxIcon.Warning,
            MessageBoxDefaultButton.Button2);
        if (result != DialogResult.Yes)
        {
            return;
        }

        var restartAfterReset = receiverHost.State == ReceiverHostState.Running;
        await receiverHost.StopAsync().ConfigureAwait(true);
        settings = settingsStore.Reset(settings.ConfigDirectory);
        await ConfigureMqttAsync(showErrors: false).ConfigureAwait(true);
        diagnosticsForm?.RefreshSnapshot();
        if (restartAfterReset)
        {
            await StartReceiverAsync().ConfigureAwait(true);
        }

        UpdateMenu();
    }

    private void RefreshAudioOutputDeviceMenu()
    {
        audioOutputDeviceItem.DropDownItems.Clear();

        var followDefaultItem = new ToolStripMenuItem("Follow Windows default output device")
        {
            Checked = settings.FollowDefaultAudioOutputDevice
        };
        followDefaultItem.Click += async (_, _) => await SetAudioOutputDeviceAsync(outputDeviceId: null, followDefault: true).ConfigureAwait(true);
        audioOutputDeviceItem.DropDownItems.Add(followDefaultItem);
        audioOutputDeviceItem.DropDownItems.Add(new ToolStripSeparator());

        IReadOnlyList<WasapiAudioDeviceInfo> devices;
        try
        {
            devices = WasapiAudioDeviceEnumerator.GetActiveRenderDevices();
        }
        catch (Exception ex) when (ex is InvalidOperationException
            or InvalidCastException
            or System.Runtime.InteropServices.COMException
            or System.ComponentModel.Win32Exception
            or UnauthorizedAccessException)
        {
            audioOutputDeviceItem.DropDownItems.Add(new ToolStripMenuItem($"Could not list devices: {ex.Message}") { Enabled = false });
            return;
        }

        if (devices.Count == 0)
        {
            audioOutputDeviceItem.DropDownItems.Add(new ToolStripMenuItem("No active output devices") { Enabled = false });
            return;
        }

        var selectedDeviceVisible = false;
        foreach (var device in devices)
        {
            var item = new ToolStripMenuItem(device.IsDefault ? $"{device.Name} (default)" : device.Name)
            {
                Checked = !settings.FollowDefaultAudioOutputDevice
                    && string.Equals(settings.AudioOutputDeviceId, device.Id, StringComparison.Ordinal)
            };
            if (item.Checked)
            {
                selectedDeviceVisible = true;
            }

            item.Click += async (_, _) => await SetAudioOutputDeviceAsync(device.Id, followDefault: false).ConfigureAwait(true);
            audioOutputDeviceItem.DropDownItems.Add(item);
        }

        if (!settings.FollowDefaultAudioOutputDevice && !selectedDeviceVisible)
        {
            audioOutputDeviceItem.DropDownItems.Add(new ToolStripSeparator());
            audioOutputDeviceItem.DropDownItems.Add(new ToolStripMenuItem("Selected device is not currently active")
            {
                Checked = true,
                Enabled = false
            });
        }
    }

    private async Task SetAudioOutputDeviceAsync(string? outputDeviceId, bool followDefault)
    {
        if (settings.FollowDefaultAudioOutputDevice == followDefault
            && string.Equals(settings.AudioOutputDeviceId, outputDeviceId, StringComparison.Ordinal))
        {
            return;
        }

        settings = settings with
        {
            AudioOutputDeviceId = followDefault ? null : outputDeviceId,
            FollowDefaultAudioOutputDevice = followDefault
        };
        settingsStore.Save(settings);
        await RestartReceiverIfNeededAsync().ConfigureAwait(true);
        UpdateMenu();
    }

    private void ShowDiagnostics()
    {
        if (diagnosticsForm is null || diagnosticsForm.IsDisposed)
        {
            diagnosticsForm = new DiagnosticsForm(receiverHost, settingsStore, () => settings, () => notificationRegistration.State);
            diagnosticsForm.FormClosed += (_, _) => diagnosticsForm = null;
        }

        diagnosticsForm.RefreshSnapshot();
        diagnosticsForm.Show();
        diagnosticsForm.Activate();
    }

    private void ToggleNowPlayingWindow()
    {
        if (nowPlayingForm is { Visible: true })
        {
            nowPlayingForm.Hide();
            return;
        }

        ShowNowPlayingWindow();
    }

    private void ShowNowPlayingWindow()
    {
        if (nowPlayingForm is null || nowPlayingForm.IsDisposed)
        {
            nowPlayingForm = new NowPlayingForm(SendRemoteCommandAsync);
            nowPlayingForm.FormClosed += (_, _) => nowPlayingForm = null;
        }

        RefreshNowPlayingWindow();
        nowPlayingForm.Show();
        nowPlayingForm.Activate();
    }

    private void RefreshNowPlayingWindow()
    {
        nowPlayingForm?.RefreshState(
            receiverHost.NowPlaying,
            receiverHost.State == ReceiverHostState.Running && receiverHost.RemoteControlStatus.HasSession);
    }

    private string? ExportCrashDiagnostics()
    {
        var exportPath = Path.Combine(
            settings.ConfigDirectory,
            $"winaireceiver-crash-diagnostics-{DateTimeOffset.Now:yyyyMMdd-HHmmss}.zip");
        var snapshot = ReceiverDiagnostics.Capture(
            receiverHost,
            settings,
            settingsStore.SettingsPath,
            notificationRegistration.State);
        DiagnosticsLogExporter.Export(exportPath, snapshot);
        return exportPath;
    }

    private void PromptForInitialDataFolder()
    {
        using var dialog = CreateDataFolderDialog();
        if (dialog.ShowDialog() == DialogResult.OK)
        {
            settings = settings with { ConfigDirectory = dialog.SelectedPath };
            settingsStore.Save(settings);
            UpdateMenu();
        }
    }

    private FolderBrowserDialog CreateDataFolderDialog()
    {
        return new FolderBrowserDialog
        {
            Description = "Select where WinAirReceiver stores configuration and logs.",
            SelectedPath = settings.ConfigDirectory,
            UseDescriptionForTitle = true
        };
    }

    private async Task RestartReceiverIfNeededAsync()
    {
        if (receiverHost.State != ReceiverHostState.Running)
        {
            return;
        }

        await receiverHost.StopAsync().ConfigureAwait(true);
        await receiverHost.StartAsync(settings.ToReceiverOptions()).ConfigureAwait(true);
    }

    private void NetworkChangeRecoveryRequested(object? sender, NetworkChangeRecoveryRequest request)
    {
        uiContext.Post(_ => _ = RestartReceiverAfterNetworkChangeAsync(request), null);
    }

    private async Task RestartReceiverAfterNetworkChangeAsync(NetworkChangeRecoveryRequest request)
    {
        if (exiting)
        {
            return;
        }

        if (Interlocked.Exchange(ref networkRecoveryRestarting, 1) == 1)
        {
            Interlocked.Exchange(ref networkRecoveryPending, 1);
            return;
        }

        try
        {
            NetworkChangeRecoveryRequest currentRequest = request;
            do
            {
                Interlocked.Exchange(ref networkRecoveryPending, 0);
                if (exiting || !NetworkChangeRecoveryPolicy.ShouldRecover(receiverStartRequested, receiverHost.State))
                {
                    return;
                }

                var previousState = receiverHost.State;
                var wasRunning = previousState == ReceiverHostState.Running;
                var now = DateTimeOffset.UtcNow;
                var lastRtpDataActivityAt = receiverHost.LastRtpDataActivityAt;
                var requestDetails = new Dictionary<string, object?>
                {
                    ["reason"] = currentRequest.Reason,
                    ["changeCount"] = currentRequest.ChangeCount,
                    ["requestedAt"] = currentRequest.RequestedAt.ToString("O", System.Globalization.CultureInfo.InvariantCulture),
                    ["previousState"] = previousState.ToString()
                };

                if (NetworkChangeRecoveryPolicy.ShouldSkipRestartForActivePlayback(
                    receiverStartRequested,
                    previousState,
                    lastRtpDataActivityAt,
                    now,
                    ActivePlaybackRecoveryWindow))
                {
                    receiverHost.LogStartupEvent("information", "network_change_recovery_skipped_active_playback", new Dictionary<string, object?>
                    {
                        ["reason"] = currentRequest.Reason,
                        ["changeCount"] = currentRequest.ChangeCount,
                        ["requestedAt"] = currentRequest.RequestedAt.ToString("O", System.Globalization.CultureInfo.InvariantCulture),
                        ["previousState"] = previousState.ToString(),
                        ["lastRtpDataActivityAt"] = lastRtpDataActivityAt?.ToString("O", System.Globalization.CultureInfo.InvariantCulture),
                        ["activePlaybackWindowSeconds"] = ActivePlaybackRecoveryWindow.TotalSeconds,
                        ["recheckDelaySeconds"] = ActivePlaybackRecoveryRecheckDelay.TotalSeconds
                    });

                    if (!string.Equals(currentRequest.Reason, "active_playback_recheck", StringComparison.Ordinal))
                    {
                        ScheduleActivePlaybackRecoveryRecheck();
                    }

                    return;
                }

                if (wasRunning)
                {
                    receiverHost.LogStartupEvent("information", "network_change_recovery_requested", requestDetails);
                }

                if (wasRunning || previousState == ReceiverHostState.Faulted)
                {
                    await receiverHost.StopAsync().ConfigureAwait(true);
                }

                if (exiting)
                {
                    return;
                }

                await receiverHost.StartAsync(settings.ToReceiverOptions()).ConfigureAwait(true);
                if (receiverHost.State == ReceiverHostState.Running)
                {
                    if (!wasRunning)
                    {
                        receiverHost.LogStartupEvent("information", "network_change_recovery_requested", requestDetails);
                    }

                    receiverHost.LogStartupEvent("information", "network_change_recovery_completed", new Dictionary<string, object?>
                    {
                        ["reason"] = currentRequest.Reason,
                        ["previousState"] = previousState.ToString(),
                        ["state"] = receiverHost.State.ToString(),
                        ["localAddress"] = receiverHost.LocalAddress?.ToString()
                    });
                }

                currentRequest = new NetworkChangeRecoveryRequest("coalesced_network_changed", 1, DateTimeOffset.Now);
            }
            while (Interlocked.Exchange(ref networkRecoveryPending, 0) == 1);
        }
        catch (Exception ex) when (ex is InvalidOperationException
            or OperationCanceledException
            or ObjectDisposedException
            or IOException
            or System.ComponentModel.Win32Exception)
        {
            TryLogStartupEvent("warning", "network_change_recovery_failed", new Dictionary<string, object?>
            {
                ["message"] = ex.Message
            });
        }
        finally
        {
            Interlocked.Exchange(ref networkRecoveryRestarting, 0);
            if (!exiting && Interlocked.Exchange(ref networkRecoveryPending, 0) == 1)
            {
                uiContext.Post(
                    _ => _ = RestartReceiverAfterNetworkChangeAsync(new NetworkChangeRecoveryRequest(
                        "coalesced_network_changed",
                        1,
                        DateTimeOffset.Now)),
                    null);
            }
        }
    }

    private void ScheduleActivePlaybackRecoveryRecheck()
    {
        if (Interlocked.Exchange(ref networkRecoveryActivePlaybackRecheckPending, 1) == 1)
        {
            return;
        }

        _ = Task.Run(async () =>
        {
            try
            {
                await Task.Delay(ActivePlaybackRecoveryRecheckDelay).ConfigureAwait(false);
                if (exiting)
                {
                    return;
                }

                uiContext.Post(
                    _ => _ = RestartReceiverAfterNetworkChangeAsync(new NetworkChangeRecoveryRequest(
                        "active_playback_recheck",
                        1,
                        DateTimeOffset.Now)),
                    null);
            }
            catch (Exception ex) when (ex is ObjectDisposedException
                or InvalidOperationException
                or System.ComponentModel.InvalidAsynchronousStateException)
            {
                TryLogStartupEvent("warning", "network_change_recovery_recheck_failed", new Dictionary<string, object?>
                {
                    ["message"] = ex.Message
                });
            }
            finally
            {
                Interlocked.Exchange(ref networkRecoveryActivePlaybackRecheckPending, 0);
            }
        });
    }

    private void TryLogStartupEvent(string level, string eventName, IReadOnlyDictionary<string, object?> details)
    {
        TryLogEvent(level, LogStages.Startup, eventName, details);
    }

    private void TryLogEvent(
        string level,
        string stage,
        string eventName,
        IReadOnlyDictionary<string, object?> details)
    {
        try
        {
            receiverHost.LogEvent(level, stage, eventName, details);
        }
        catch (ObjectDisposedException)
        {
        }
    }

    private void LogNativeMediaFailure(string stage, string eventName, Exception exception)
    {
        TryLogEvent("warning", stage, eventName, new Dictionary<string, object?>
        {
            ["exceptionType"] = exception.GetType().Name,
            ["message"] = exception.Message
        });
    }

    private void OpenCurrentLog()
    {
        if (!string.IsNullOrWhiteSpace(receiverHost.LogPath) && File.Exists(receiverHost.LogPath))
        {
            OpenPath(receiverHost.LogPath);
            return;
        }

        OpenPath(settings.ConfigDirectory);
    }

    private static void OpenPath(string path)
    {
        try
        {
            if (!File.Exists(path))
            {
                Directory.CreateDirectory(path);
            }

            Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception or IOException or UnauthorizedAccessException)
        {
            MessageBox.Show(ex.Message, "WinAirReceiver", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    private async Task ExitAsync()
    {
        if (exiting)
        {
            return;
        }

        exiting = true;
        receiverStartRequested = false;
        await senderCoordinator.StopAsync().ConfigureAwait(true);
        await receiverHost.StopAsync().ConfigureAwait(true);
        notifyIcon.Visible = false;
        ExitThread();
    }

    private void ReceiverHostStateChanged(object? sender, EventArgs e)
    {
        uiContext.Post(_ =>
        {
            UpdateMenu();
            diagnosticsForm?.RefreshSnapshot();
            RefreshNowPlayingWindow();
            mqttEventBridge.PublishState(receiverHost.State, receiverHost.RemoteControlStatus);
        }, null);
    }

    private void SenderCoordinatorStatusChanged(object? sender, EventArgs e)
    {
        uiContext.Post(_ => UpdateMenu(), null);
    }

    private void ReceiverHostNowPlayingChanged(object? sender, EventArgs e)
    {
        if (Interlocked.Exchange(ref nowPlayingRefreshPending, 1) == 1)
        {
            return;
        }

        uiContext.Post(_ =>
        {
            Interlocked.Exchange(ref nowPlayingRefreshPending, 0);
            UpdateMenu();
            diagnosticsForm?.RefreshNowPlaying();
            RefreshNowPlayingWindow();
            mqttEventBridge.PublishNowPlaying(receiverHost.NowPlaying);
        }, null);
    }

    private void ReceiverHostRemoteControlChanged(object? sender, EventArgs e)
    {
        uiContext.Post(_ =>
        {
            UpdateMenu();
            diagnosticsForm?.RefreshSnapshot();
            RefreshNowPlayingWindow();
            mqttEventBridge.PublishState(receiverHost.State, receiverHost.RemoteControlStatus);
        }, null);
    }

    private void UpdateMenu()
    {
        var hostState = receiverHost.State;
        var nowPlaying = receiverHost.NowPlaying;
        var remoteControlStatus = receiverHost.RemoteControlStatus;
        var ui = ReceiverUiState.Project(
            hostState,
            nowPlaying,
            receiverHost.LocalAddress,
            receiverHost.LastError);
        statusItem.Text = ui.StatusText;
        nowPlayingItem.Text = ui.NowPlayingText;
        nowPlayingItem.Enabled = true;
        startItem.Enabled = hostState is ReceiverHostState.Stopped or ReceiverHostState.Faulted;
        stopItem.Enabled = hostState is ReceiverHostState.Starting or ReceiverHostState.Running;
        remoteControlItem.Text = remoteControlStatus.HasSession
            ? "Remote control: available"
            : "Remote control: waiting";
        remoteControlItem.Enabled = hostState == ReceiverHostState.Running && remoteControlStatus.HasSession;
        remotePlayPauseItem.Enabled = remoteControlItem.Enabled;
        remotePreviousItem.Enabled = remoteControlItem.Enabled;
        remoteNextItem.Enabled = remoteControlItem.Enabled;
        var senderStatus = senderCoordinator.Status;
        castSystemAudioItem.Text = senderStatus.State switch
        {
            SenderCoordinatorState.Connecting => $"Connecting to {senderStatus.TargetName}...",
            SenderCoordinatorState.Streaming => $"Casting system audio: {senderStatus.TargetName}",
            SenderCoordinatorState.Faulted => "Casting stopped (error)",
            _ => "Cast system audio to (experimental)"
        };
        castSystemAudioItem.Enabled = senderStatus.State != SenderCoordinatorState.Connecting;
        stopCastingItem.Enabled = senderStatus.State != SenderCoordinatorState.Stopped;
        receiverNameItem.Text = $"Receiver name: {settings.ReceiverName}";
        airPlayPasswordItem.Text = string.IsNullOrWhiteSpace(settings.AirPlayPassword)
            ? "Set AirPlay password..."
            : "Change AirPlay password...";
        clearAirPlayPasswordItem.Enabled = !string.IsNullOrWhiteSpace(settings.AirPlayPassword);
        audioOutputDeviceItem.Text = settings.FollowDefaultAudioOutputDevice
            ? "Output device: Windows default"
            : "Output device: selected";
        diagnosticsItem.Enabled = true;
        openDataFolderItem.Text = $"Open data folder: {settings.ConfigDirectory}";
        openLogFileItem.Enabled = !string.IsNullOrWhiteSpace(receiverHost.LogPath);
        selectRaopKeyItem.Text = string.IsNullOrWhiteSpace(settings.RaopKeyFile)
            ? "Select RAOP key file..."
            : "Change RAOP key file...";
        localWebServiceItem.Checked = settings.LocalWebServiceEnabled;
        fileUploadItem.Checked = settings.FileUploadEnabled;
        statusPageItem.Checked = settings.StatusPageEnabled;
        fileUploadItem.Enabled = settings.LocalWebServiceEnabled;
        statusPageItem.Enabled = settings.LocalWebServiceEnabled;
        var notificationState = notificationRegistration.State;
        enableNotificationsItem.Text = notificationState.NotificationsAvailable
            ? "Notifications: enabled"
            : "Enable notifications";
        enableNotificationsItem.Enabled = !notificationState.NotificationsAvailable;
        receiveFolderItem.Text = $"Receive folder: {settings.ReceiveFolder}";
        mqttSettingsItem.Text = settings.MqttEnabled ? "MQTT events: enabled..." : "MQTT events...";
        notifyIcon.Text = ui.NotifyText;
        UpdateTrayIcon(ui.VisualState);
        systemMediaCoordinator.Refresh(hostState, nowPlaying);
        toastNotificationCoordinator.Refresh(hostState, remoteControlStatus, receiverHost.LastError, DateTimeOffset.Now);
    }

    private void EnableNotifications()
    {
        var state = notificationRegistration.TryEnableByUser();
        TryLogStartupEvent("information", "notification_registration_state", new Dictionary<string, object?>
        {
            ["portableMode"] = state.PortableMode,
            ["processAumidSet"] = state.ProcessAumidSet,
            ["startMenuShortcutPresent"] = state.StartMenuShortcutPresent,
            ["notificationsAvailable"] = state.NotificationsAvailable,
            ["info"] = state.Info,
            ["error"] = state.Error
        });
        diagnosticsForm?.RefreshSnapshot();
        UpdateMenu();
    }

    private void UpdateTrayIcon(ReceiverUiVisualState visualState)
    {
        if (renderedTrayIconState == visualState)
        {
            return;
        }

        var previousIcon = renderedTrayIcon;
        renderedTrayIcon = TrayIconRenderer.CreateIcon(visualState);
        renderedTrayIconState = visualState;
        notifyIcon.Icon = renderedTrayIcon;
        previousIcon?.Dispose();
    }

    private static void ShowError(string title, string message)
    {
        MessageBox.Show(message, title, MessageBoxButtons.OK, MessageBoxIcon.Error);
    }

    private void ShowCloudSyncWarningIfNeeded()
    {
        if (!settings.LocalWebServiceEnabled || !settings.FileUploadEnabled)
        {
            return;
        }

        var warning = ReceiveFolderUploadHandler.GetCloudSyncWarning(settings.ReceiveFolder);
        if (!string.IsNullOrWhiteSpace(warning))
        {
            ShowInfo("WinAirReceiver file upload", warning);
        }
    }

    private static void ShowInfo(string title, string message)
    {
        MessageBox.Show(message, title, MessageBoxButtons.OK, MessageBoxIcon.Information);
    }

    private static ToastNotificationPreferences CreateNotificationPreferences(WindowsReceiverSettings settings)
    {
        return new ToastNotificationPreferences(
            settings.NotificationFaultEnabled,
            settings.NotificationUnexpectedDisconnectEnabled,
            settings.NotificationSenderConnectedEnabled);
    }
}
