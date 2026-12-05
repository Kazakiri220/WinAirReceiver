// SPDX-License-Identifier: GPL-3.0-or-later

using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using WinAirReceiver.Audio;
using WinAirReceiver.Control;
using WinAirReceiver.Diagnostics;
using WinAirReceiver.Http;
using WinAirReceiver.Network;
using WinAirReceiver.Sender;
using WinAirReceiver.Windows.FileExchange;
using WinAirReceiver.Windows.FileReceive;
using WinAirReceiver.Playback;

namespace WinAirReceiver.Windows;

internal sealed class TrayApplicationContext : ApplicationContext
{
    private static readonly TimeSpan ActivePlaybackRecoveryWindow = TimeSpan.FromSeconds(2);
    private static readonly TimeSpan ActivePlaybackRecoveryRecheckDelay = TimeSpan.FromSeconds(5);

    private readonly SynchronizationContext uiContext;
    private readonly string? explicitConfigDirectory;
    private readonly WindowsReceiverSettingsStore settingsStore;
    private readonly FileExchangeCoordinator fileExchangeCoordinator;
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
    private readonly ToolStripMenuItem openMainItem;
    private readonly ToolStripMenuItem fileExchangeOpenItem;
    private readonly ToolStripMenuItem toggleReceiverItem;
    private readonly ToolStripMenuItem diagnosticsItem;
    private readonly ToolStripMenuItem castSystemAudioItem;
    private readonly ToolStripMenuItem exitItem;
    private readonly Func<string?> crashDiagnosticsExporter;
    private WindowsReceiverSettings settings;
    private DiagnosticsForm? diagnosticsForm;
    private MainForm? mainForm;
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
        NativeIntegrationStartupOptions? nativeIntegrationOptions = null,
        bool startMinimized = false)
    {
        uiContext = SynchronizationContext.Current ?? new WindowsFormsSynchronizationContext();
        var hasCommandLineConfigDirectory = !string.IsNullOrWhiteSpace(configDirectory);
        explicitConfigDirectory = hasCommandLineConfigDirectory ? configDirectory : null;
        settingsStore = hasCommandLineConfigDirectory
            ? new WindowsReceiverSettingsStore(Path.Combine(configDirectory!, "settings.json"))
            : new WindowsReceiverSettingsStore();
        var loadResult = settingsStore.LoadOrCreate();
        settings = hasCommandLineConfigDirectory
            ? settingsStore.Save(loadResult.Settings with { ConfigDirectory = configDirectory! })
            : loadResult.Settings;
        UiStrings.ApplyPreference(settings.UiLanguage);
        ModernPalette.ApplyTheme(settings.UiTheme);

        fileExchangeCoordinator = new FileExchangeCoordinator(uiContext);
        fileExchangeCoordinator.MessageReceived += FileExchangeMessageReceived;
        receiverHost = new ReceiverHost(fileExchangeCoordinator);
        receiverHost.SetLocalPlaybackVolume(settings.LocalVolumePercent, settings.LocalMuted);
        receiverHost.StateChanged += ReceiverHostStateChanged;
        receiverHost.FileReceived += ReceiverHostFileReceived;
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
        openMainItem = new ToolStripMenuItem(UiStrings.T("打开主面板", "Open WinAirReceiver"), null, (_, _) => ShowMainForm(MainTab.Exchange))
        {
            Font = new Font(SystemFonts.MenuFont ?? System.Windows.Forms.Control.DefaultFont, FontStyle.Bold)
        };
        fileExchangeOpenItem = new ToolStripMenuItem(UiStrings.T("文件与文本互传...", "File & Text Exchange..."), null, (_, _) => ShowMainForm(MainTab.Exchange));
        toggleReceiverItem = new ToolStripMenuItem(UiStrings.T("停止接收服务", "Stop Receiver"), null, async (_, _) => await ToggleReceiverAsync().ConfigureAwait(true));
        diagnosticsItem = new ToolStripMenuItem(UiStrings.T("排障与诊断...", "Diagnostics..."), null, (_, _) => ShowDiagnostics());
        castSystemAudioItem = new ToolStripMenuItem();
        exitItem = new ToolStripMenuItem(UiStrings.T("退出", "Exit"), null, async (_, _) => await ExitAsync().ConfigureAwait(true));

        var menu = new ContextMenuStrip();
        menu.Items.AddRange([
            statusItem,
            openMainItem,
            fileExchangeOpenItem,
            new ToolStripSeparator(),
            toggleReceiverItem,
            diagnosticsItem,
            new ToolStripSeparator(),
            exitItem]);

        notifyIcon = new NotifyIcon
        {
            ContextMenuStrip = menu,
            Icon = SystemIcons.Application,
            Text = "WinAirReceiver",
            Visible = true
        };
        notifyIcon.DoubleClick += (_, _) =>
        {
            var hasTrack = !string.IsNullOrWhiteSpace(receiverHost.NowPlaying.Title);
            ShowMainForm(hasTrack ? MainTab.NowPlaying : MainTab.Exchange);
        };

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

        if (!startMinimized)
        {
            ShowMainForm(MainTab.Exchange);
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
            exiting = true;
            fileExchangeCoordinator.MessageReceived -= FileExchangeMessageReceived;
            receiverHost.FileReceived -= ReceiverHostFileReceived;
            notifyIcon.Visible = false;
            networkChangeRecovery.Dispose();
            systemMediaCoordinator.Dispose();
            nativeMediaWindow?.Dispose();
            senderCoordinator.StatusChanged -= SenderCoordinatorStatusChanged;
            notifyIcon.Dispose();
            renderedTrayIcon?.Dispose();
            var main = mainForm;
            mainForm = null;
            main?.CloseForExit();
            main?.Dispose();
            diagnosticsForm?.Dispose();
            senderCoordinator.DisposeAsync().AsTask().GetAwaiter().GetResult();
            mqttEventBridge.DisposeAsync().AsTask().GetAwaiter().GetResult();
            fileExchangeCoordinator.Stop();
            fileExchangeCoordinator.Dispose();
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

    private async Task ToggleReceiverAsync()
    {
        if (receiverHost.State is ReceiverHostState.Running or ReceiverHostState.Starting)
        {
            await StopReceiverAsync().ConfigureAwait(true);
        }
        else
        {
            await StartReceiverAsync().ConfigureAwait(true);
        }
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

    private async Task SaveReceiverNameAsync(string rawName)
    {
        var receiverName = string.IsNullOrWhiteSpace(rawName)
            ? ReceiverDefaults.DefaultReceiverName
            : rawName.Trim();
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

    private async Task SetAirPlayPasswordValueAsync(string rawPassword)
    {
        var password = rawPassword.Trim();
        if (string.IsNullOrWhiteSpace(password))
        {
            ShowError(UiStrings.T("未修改密码", "AirPlay password not changed."), UiStrings.T("请输入非空密码，或点击“清除”。", "Enter a non-empty password, or click Clear."));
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

    private async Task SetStartOnLaunchAsync(bool enabled)
    {
        if (settings.StartReceiverOnLaunch == enabled)
        {
            return;
        }

        settings = settings with { StartReceiverOnLaunch = enabled };
        settingsStore.Save(settings);
        UpdateMenu();
        await Task.CompletedTask.ConfigureAwait(true);
    }

    private async Task SetUiLanguageAsync(string language)
    {
        var updated = settingsStore.Save(settings with { UiLanguage = language });
        settings = updated;
        UiStrings.ApplyPreference(settings.UiLanguage);
        UpdateMenu();
        await Task.CompletedTask.ConfigureAwait(true);
    }

    private async Task SetUiThemeAsync(string theme)
    {
        var updated = settingsStore.Save(settings with { UiTheme = theme });
        settings = updated;
        ModernPalette.ApplyTheme(settings.UiTheme);
        UpdateMenu();
        await Task.CompletedTask.ConfigureAwait(true);
    }

    private Task SetRunAtLoginAsync(bool enabled)
    {
        if (!WindowsStartupRegistrar.TrySetEnabled(enabled, explicitConfigDirectory, out var error))
        {
            ShowError(
                UiStrings.T("无法修改开机启动", "Could not update Windows startup setting."),
                error ?? UiStrings.T("写入系统启动项失败。", "Could not update startup registry entry."));
        }

        mainForm?.RefreshState();
        return Task.CompletedTask;
    }

    private async Task SetPersistentUploadAsync(bool enabled)
    {
        var updated = enabled && !settings.LocalWebServiceEnabled
            ? settings with { LocalWebServiceEnabled = true, FileUploadEnabled = true }
            : settings with { FileUploadEnabled = enabled };
        if (updated == settings)
        {
            return;
        }

        settings = settingsStore.Save(updated);
        await RestartReceiverIfNeededAsync().ConfigureAwait(true);
        UpdateMenu();
        ShowCloudSyncWarningIfNeeded();
    }

    private async Task SetShortcutPullAsync(bool enabled)
    {
        var key = FileExchangeSecrets.IsValidFileId(settings.ShortcutPullKey)
            ? settings.ShortcutPullKey
            : FileExchangeSecrets.GenerateFileId();
        var updated = enabled && !settings.LocalWebServiceEnabled
            ? settings with { LocalWebServiceEnabled = true, ShortcutPullEnabled = true, ShortcutPullKey = key }
            : settings with { ShortcutPullEnabled = enabled, ShortcutPullKey = key };
        if (updated == settings)
        {
            return;
        }

        settings = settingsStore.Save(updated);
        await RestartReceiverIfNeededAsync().ConfigureAwait(true);
        UpdateMenu();
    }

    private async Task<string> EnsureShortcutPullKeyAsync()
    {
        if (FileExchangeSecrets.IsValidFileId(settings.ShortcutPullKey))
        {
            return settings.ShortcutPullKey!;
        }

        var key = FileExchangeSecrets.GenerateFileId();
        settings = settingsStore.Save(settings with { ShortcutPullKey = key });
        if (settings.ShortcutPullEnabled)
        {
            await RestartReceiverIfNeededAsync().ConfigureAwait(true);
        }

        UpdateMenu();
        return key;
    }

    private async Task SetStatusPageAsync(bool enabled)
    {
        var updated = enabled && !settings.LocalWebServiceEnabled
            ? settings with { LocalWebServiceEnabled = true, StatusPageEnabled = true }
            : settings with { StatusPageEnabled = enabled };
        if (updated == settings)
        {
            return;
        }

        settings = settingsStore.Save(updated);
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
        fileExchangeCoordinator.Stop();
        await receiverHost.StopAsync().ConfigureAwait(true);
        settings = settingsStore.Reset(settings.ConfigDirectory);
        receiverHost.SetLocalPlaybackVolume(settings.LocalVolumePercent, settings.LocalMuted);
        UiStrings.ApplyPreference(settings.UiLanguage);
        ModernPalette.ApplyTheme(settings.UiTheme);
        await ConfigureMqttAsync(showErrors: false).ConfigureAwait(true);
        diagnosticsForm?.RefreshSnapshot();
        if (restartAfterReset)
        {
            await StartReceiverAsync().ConfigureAwait(true);
        }

        UpdateMenu();
    }

    private async Task SetAudioOutputDeviceAsync(string? outputDeviceId, string? outputDeviceName, bool followDefault)
    {
        var normalizedName = followDefault || string.IsNullOrWhiteSpace(outputDeviceId) || string.IsNullOrWhiteSpace(outputDeviceName)
            ? null
            : outputDeviceName.Trim();
        if (settings.FollowDefaultAudioOutputDevice == followDefault
            && string.Equals(settings.AudioOutputDeviceId, outputDeviceId, StringComparison.Ordinal)
            && string.Equals(settings.AudioOutputDeviceName, normalizedName, StringComparison.Ordinal))
        {
            return;
        }

        settings = settings with
        {
            AudioOutputDeviceId = followDefault ? null : outputDeviceId,
            AudioOutputDeviceName = normalizedName,
            FollowDefaultAudioOutputDevice = followDefault
        };
        settings = settingsStore.Save(settings);
        await RestartReceiverIfNeededAsync().ConfigureAwait(true);
        UpdateMenu();
    }

    private Task SaveLocalVolumeAsync(int volumePercent, bool muted)
    {
        var clamped = Math.Clamp(volumePercent, 0, 100);
        receiverHost.SetLocalPlaybackVolume(clamped, muted);
        if (settings.LocalVolumePercent == clamped && settings.LocalMuted == muted)
        {
            return Task.CompletedTask;
        }

        settings = settingsStore.Save(settings with
        {
            LocalVolumePercent = clamped,
            LocalMuted = muted
        });
        mainForm?.RefreshNowPlayingState();
        return Task.CompletedTask;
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

    private void ShowMainForm(MainTab tab)
    {
        if (mainForm is null || mainForm.IsDisposed)
        {
            mainForm = new MainForm(
                fileExchangeCoordinator,
                receiverHost,
                senderCoordinator,
                senderTargetBrowser,
                () => settings,
                () => notificationRegistration.State,
                EnsureFileExchangeRuntimeAsync,
                ToggleReceiverAsync,
                SendRemoteCommandAsync,
                SaveReceiverNameAsync,
                SetAirPlayPasswordValueAsync,
                ClearAirPlayPasswordAsync,
                SetAudioOutputDeviceAsync,
                SaveLocalVolumeAsync,
                SetStartOnLaunchAsync,
                SetUiLanguageAsync,
                SetUiThemeAsync,
                WindowsStartupRegistrar.IsEnabled,
                SetRunAtLoginAsync,
                SetPersistentUploadAsync,
                SetShortcutPullAsync,
                EnsureShortcutPullKeyAsync,
                SetStatusPageAsync,
                ChangeReceiveFolderAsync,
                () => OpenPath(settings.ReceiveFolder),
                () => OpenPath(settings.ConfigDirectory),
                EnableNotifications,
                ConfigureMqttByUserAsync,
                SelectRaopKeyFileAsync,
                ResetSettingsAsync,
                ShowDiagnostics,
                StartCastingAsync,
                StopCastingAsync);
            mainForm.FormClosed += (_, _) => mainForm = null;
        }

        mainForm.ShowTab(tab);
    }

    private async Task<bool> EnsureFileExchangeRuntimeAsync()
    {
        receiverStartRequested = true;
        var hadLocalWebService = settings.LocalWebServiceEnabled;
        if (!hadLocalWebService)
        {
            settings = settingsStore.Save(EnableLocalWebForFileExchange(settings));
        }

        if (receiverHost.State == ReceiverHostState.Running && !hadLocalWebService)
        {
            await receiverHost.StopAsync().ConfigureAwait(true);
        }

        if (receiverHost.State is ReceiverHostState.Stopped or ReceiverHostState.Faulted)
        {
            await receiverHost.StartAsync(settings.ToReceiverOptions()).ConfigureAwait(true);
        }

        for (var attempt = 0; attempt < 100; attempt++)
        {
            if (receiverHost.State is ReceiverHostState.Running or ReceiverHostState.Faulted or ReceiverHostState.Stopped)
            {
                break;
            }

            await Task.Delay(50).ConfigureAwait(true);
        }

        UpdateMenu();
        return receiverHost.State == ReceiverHostState.Running;
    }

    internal static WindowsReceiverSettings EnableLocalWebForFileExchange(WindowsReceiverSettings value)
    {
        return value.LocalWebServiceEnabled
            ? value
            : value with { LocalWebServiceEnabled = true };
    }

    private void RefreshNowPlayingWindow()
    {
        mainForm?.RefreshNowPlayingState();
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
        fileExchangeCoordinator.Stop();
        await senderCoordinator.StopAsync().ConfigureAwait(true);
        await receiverHost.StopAsync().ConfigureAwait(true);
        notifyIcon.Visible = false;
        ExitThread();
    }

    private void ReceiverHostFileReceived(object? sender, EventArgs e)
    {
        var receipt = receiverHost.LastReceivedFile;
        uiContext.Post(_ =>
        {
            if (!exiting && receipt is not null)
            {
                notifyIcon.ShowBalloonTip(
                    3000,
                    UiStrings.T("已收到文件", "File received"),
                    UiStrings.T(
                        $"{receipt.DisplayName}\n点击托盘图标可打开接收目录。",
                        $"{receipt.DisplayName}\nOpen WinAirReceiver to view your receive folder."),
                    ToolTipIcon.Info);
            }
        }, null);
    }

    private void FileExchangeMessageReceived(object? sender, WinAirReceiver.Http.SharedMessageSnapshot message)
    {
        uiContext.Post(_ =>
        {
            if (exiting)
            {
                return;
            }

            if (mainForm is null || !mainForm.Visible)
            {
                var preview = message.Text.Length > 60 ? message.Text[..60] + "..." : message.Text;
                notifyIcon.ShowBalloonTip(
                    3000,
                    UiStrings.T("收到手机文本", "Text received"),
                    preview,
                    ToolTipIcon.Info);
            }

            mainForm?.RefreshState();
        }, null);
    }

    private void ReceiverHostStateChanged(object? sender, EventArgs e)
    {
        uiContext.Post(_ =>
        {
            UpdateMenu();
            mainForm?.RefreshState();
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
        statusItem.Text = hostState switch
        {
            ReceiverHostState.Running => string.IsNullOrWhiteSpace(nowPlaying.Title)
                ? UiStrings.T($"运行中 · {settings.ReceiverName}", $"Running · {settings.ReceiverName}")
                : UiStrings.T($"正在播放 · {nowPlaying.Title}", $"Playing · {nowPlaying.Title}"),
            ReceiverHostState.Starting => UiStrings.T("正在启动...", "Starting..."),
            ReceiverHostState.Stopping => UiStrings.T("正在停止...", "Stopping..."),
            ReceiverHostState.Faulted => UiStrings.T("服务异常", "Faulted"),
            _ => UiStrings.T("已停止", "Stopped")
        };
        openMainItem.Text = UiStrings.T("打开主面板", "Open WinAirReceiver");
        fileExchangeOpenItem.Text = UiStrings.T("文件与文本互传...", "File & Text Exchange...");
        diagnosticsItem.Text = UiStrings.T("排障与诊断...", "Diagnostics...");
        exitItem.Text = UiStrings.T("退出", "Exit");
        toggleReceiverItem.Text = hostState is ReceiverHostState.Running or ReceiverHostState.Starting
            ? UiStrings.T("停止接收服务", "Stop Receiver")
            : UiStrings.T("启动接收服务", "Start Receiver");
        toggleReceiverItem.Enabled = hostState is not (ReceiverHostState.Starting or ReceiverHostState.Stopping);
        notifyIcon.Text = ui.NotifyText;
        UpdateTrayIcon(ui.VisualState);
        systemMediaCoordinator.Refresh(hostState, nowPlaying);
        toastNotificationCoordinator.Refresh(hostState, remoteControlStatus, receiverHost.LastError, DateTimeOffset.Now);
        mainForm?.RefreshState();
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
