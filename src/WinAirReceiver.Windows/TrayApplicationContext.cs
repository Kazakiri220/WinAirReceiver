// SPDX-License-Identifier: GPL-3.0-or-later

using System.Diagnostics;
using WinAirReceiver.Audio;
using WinAirReceiver.Control;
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
    private readonly NotifyIcon notifyIcon;
    private readonly ToolStripMenuItem statusItem;
    private readonly ToolStripMenuItem nowPlayingItem;
    private readonly ToolStripMenuItem startItem;
    private readonly ToolStripMenuItem stopItem;
    private readonly ToolStripMenuItem remoteControlItem;
    private readonly ToolStripMenuItem remotePlayPauseItem;
    private readonly ToolStripMenuItem remotePreviousItem;
    private readonly ToolStripMenuItem remoteNextItem;
    private readonly ToolStripMenuItem receiverNameItem;
    private readonly ToolStripMenuItem airPlayPasswordItem;
    private readonly ToolStripMenuItem clearAirPlayPasswordItem;
    private readonly ToolStripMenuItem audioOutputDeviceItem;
    private readonly ToolStripMenuItem diagnosticsItem;
    private readonly ToolStripMenuItem openDataFolderItem;
    private readonly ToolStripMenuItem openLogFileItem;
    private readonly ToolStripMenuItem selectRaopKeyItem;
    private WindowsReceiverSettings settings;
    private DiagnosticsForm? diagnosticsForm;
    private int nowPlayingRefreshPending;
    private int networkRecoveryRestarting;
    private int networkRecoveryPending;
    private int networkRecoveryActivePlaybackRecheckPending;
    private bool receiverStartRequested;
    private bool exiting;

    public TrayApplicationContext(string? configDirectory = null)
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
        networkChangeRecovery = new NetworkChangeRecoveryService();
        networkChangeRecovery.RecoveryRequested += NetworkChangeRecoveryRequested;

        statusItem = new ToolStripMenuItem { Enabled = false };
        nowPlayingItem = new ToolStripMenuItem { Enabled = false };
        startItem = new ToolStripMenuItem("Start receiver", null, async (_, _) => await StartReceiverAsync().ConfigureAwait(true));
        stopItem = new ToolStripMenuItem("Stop receiver", null, async (_, _) => await StopReceiverAsync().ConfigureAwait(true));
        remoteControlItem = new ToolStripMenuItem("Remote control");
        remotePlayPauseItem = new ToolStripMenuItem("Play/Pause", null, async (_, _) => await SendRemoteCommandAsync(DacpRemoteCommand.PlayPause).ConfigureAwait(true));
        remotePreviousItem = new ToolStripMenuItem("Previous", null, async (_, _) => await SendRemoteCommandAsync(DacpRemoteCommand.Previous).ConfigureAwait(true));
        remoteNextItem = new ToolStripMenuItem("Next", null, async (_, _) => await SendRemoteCommandAsync(DacpRemoteCommand.Next).ConfigureAwait(true));
        remoteControlItem.DropDownItems.Add(remotePlayPauseItem);
        remoteControlItem.DropDownItems.Add(remotePreviousItem);
        remoteControlItem.DropDownItems.Add(remoteNextItem);
        receiverNameItem = new ToolStripMenuItem("Receiver name...", null, async (_, _) => await SetReceiverNameAsync().ConfigureAwait(true));
        airPlayPasswordItem = new ToolStripMenuItem("Set AirPlay password...", null, async (_, _) => await SetAirPlayPasswordAsync().ConfigureAwait(true));
        clearAirPlayPasswordItem = new ToolStripMenuItem("Clear AirPlay password", null, async (_, _) => await ClearAirPlayPasswordAsync().ConfigureAwait(true));
        audioOutputDeviceItem = new ToolStripMenuItem("Output device");
        audioOutputDeviceItem.DropDownOpening += (_, _) => RefreshAudioOutputDeviceMenu();
        diagnosticsItem = new ToolStripMenuItem("Diagnostics...", null, (_, _) => ShowDiagnostics());
        openDataFolderItem = new ToolStripMenuItem("Open data folder", null, (_, _) => OpenPath(settings.ConfigDirectory));
        openLogFileItem = new ToolStripMenuItem("Open current log", null, (_, _) => OpenCurrentLog());
        selectRaopKeyItem = new ToolStripMenuItem("Select RAOP key file...", null, async (_, _) => await SelectRaopKeyFileAsync().ConfigureAwait(true));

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
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(receiverNameItem);
        menu.Items.Add(airPlayPasswordItem);
        menu.Items.Add(clearAirPlayPasswordItem);
        menu.Items.Add(audioOutputDeviceItem);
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
        notifyIcon.DoubleClick += (_, _) => OpenPath(settings.ConfigDirectory);

        UpdateMenu();

        if (loadResult.Created && !hasCommandLineConfigDirectory)
        {
            PromptForInitialDataFolder();
        }

        if (settings.StartReceiverOnLaunch)
        {
            _ = StartReceiverAsync();
        }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            notifyIcon.Visible = false;
            networkChangeRecovery.Dispose();
            notifyIcon.Dispose();
            diagnosticsForm?.Dispose();
            receiverHost.Dispose();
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

    private async Task ResetSettingsAsync()
    {
        var result = MessageBox.Show(
            "Reset WinAirReceiver settings to defaults? This keeps the current data folder and existing logs, but clears the receiver name, AirPlay password, output-device selection, selected RAOP key path, and development key auto-detection.",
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
            diagnosticsForm = new DiagnosticsForm(receiverHost, settingsStore, () => settings);
            diagnosticsForm.FormClosed += (_, _) => diagnosticsForm = null;
        }

        diagnosticsForm.RefreshSnapshot();
        diagnosticsForm.Show();
        diagnosticsForm.Activate();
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
        try
        {
            receiverHost.LogStartupEvent(level, eventName, details);
        }
        catch (ObjectDisposedException)
        {
        }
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
        }, null);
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
        }, null);
    }

    private void ReceiverHostRemoteControlChanged(object? sender, EventArgs e)
    {
        uiContext.Post(_ =>
        {
            UpdateMenu();
            diagnosticsForm?.RefreshSnapshot();
        }, null);
    }

    private void UpdateMenu()
    {
        var remoteControlStatus = receiverHost.RemoteControlStatus;
        statusItem.Text = GetStatusText();
        nowPlayingItem.Text = GetNowPlayingMenuText(receiverHost.NowPlaying);
        startItem.Enabled = receiverHost.State is ReceiverHostState.Stopped or ReceiverHostState.Faulted;
        stopItem.Enabled = receiverHost.State is ReceiverHostState.Starting or ReceiverHostState.Running;
        remoteControlItem.Text = remoteControlStatus.HasSession
            ? "Remote control: available"
            : "Remote control: waiting";
        remoteControlItem.Enabled = receiverHost.State == ReceiverHostState.Running && remoteControlStatus.HasSession;
        remotePlayPauseItem.Enabled = remoteControlItem.Enabled;
        remotePreviousItem.Enabled = remoteControlItem.Enabled;
        remoteNextItem.Enabled = remoteControlItem.Enabled;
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
        notifyIcon.Text = TrimNotifyText(GetNotifyText(receiverHost.NowPlaying));
    }

    private string GetStatusText()
    {
        return receiverHost.State switch
        {
            ReceiverHostState.Running when receiverHost.LocalAddress is not null => $"Status: running on {receiverHost.LocalAddress}",
            ReceiverHostState.Faulted when !string.IsNullOrWhiteSpace(receiverHost.LastError) => $"Status: failed - {receiverHost.LastError}",
            _ => $"Status: {receiverHost.State.ToString().ToLowerInvariant()}"
        };
    }

    private string GetNotifyText(NowPlayingState nowPlaying)
    {
        if (HasNowPlayingMetadata(nowPlaying))
        {
            return $"WinAirReceiver - {GetTrackDisplayText(nowPlaying)}";
        }

        return $"WinAirReceiver - {receiverHost.State}";
    }

    private static string GetNowPlayingMenuText(NowPlayingState nowPlaying)
    {
        return HasNowPlayingMetadata(nowPlaying)
            ? $"Now playing: {GetTrackDisplayText(nowPlaying)}"
            : "Now playing: (waiting for metadata)";
    }

    private static string GetTrackDisplayText(NowPlayingState nowPlaying)
    {
        if (!string.IsNullOrWhiteSpace(nowPlaying.Title) && !string.IsNullOrWhiteSpace(nowPlaying.Artist))
        {
            return $"{nowPlaying.Title} - {nowPlaying.Artist}";
        }

        if (!string.IsNullOrWhiteSpace(nowPlaying.Title))
        {
            return nowPlaying.Title;
        }

        if (!string.IsNullOrWhiteSpace(nowPlaying.Artist))
        {
            return nowPlaying.Artist;
        }

        return "(unknown track)";
    }

    private static bool HasNowPlayingMetadata(NowPlayingState nowPlaying)
    {
        return !string.IsNullOrWhiteSpace(nowPlaying.Title)
            || !string.IsNullOrWhiteSpace(nowPlaying.Artist)
            || !string.IsNullOrWhiteSpace(nowPlaying.Album);
    }

    private static string TrimNotifyText(string text)
    {
        const int maximumNotifyTextLength = 63;
        return text.Length <= maximumNotifyTextLength ? text : text[..maximumNotifyTextLength];
    }

    private static void ShowError(string title, string message)
    {
        MessageBox.Show(message, title, MessageBoxButtons.OK, MessageBoxIcon.Error);
    }
}
