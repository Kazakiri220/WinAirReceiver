// SPDX-License-Identifier: GPL-3.0-or-later

using System.Diagnostics;
using WinAirReceiver.Audio;

namespace WinAirReceiver.Windows;

internal sealed class TrayApplicationContext : ApplicationContext
{
    private readonly SynchronizationContext uiContext;
    private readonly WindowsReceiverSettingsStore settingsStore;
    private readonly ReceiverHost receiverHost;
    private readonly NotifyIcon notifyIcon;
    private readonly ToolStripMenuItem statusItem;
    private readonly ToolStripMenuItem startItem;
    private readonly ToolStripMenuItem stopItem;
    private readonly ToolStripMenuItem receiverNameItem;
    private readonly ToolStripMenuItem audioOutputDeviceItem;
    private readonly ToolStripMenuItem openDataFolderItem;
    private readonly ToolStripMenuItem openLogFileItem;
    private readonly ToolStripMenuItem selectRaopKeyItem;
    private WindowsReceiverSettings settings;
    private bool exiting;

    public TrayApplicationContext()
    {
        uiContext = SynchronizationContext.Current ?? new WindowsFormsSynchronizationContext();
        settingsStore = new WindowsReceiverSettingsStore();
        var loadResult = settingsStore.LoadOrCreate();
        settings = loadResult.Settings;

        receiverHost = new ReceiverHost();
        receiverHost.StateChanged += ReceiverHostStateChanged;

        statusItem = new ToolStripMenuItem { Enabled = false };
        startItem = new ToolStripMenuItem("Start receiver", null, async (_, _) => await StartReceiverAsync().ConfigureAwait(true));
        stopItem = new ToolStripMenuItem("Stop receiver", null, async (_, _) => await StopReceiverAsync().ConfigureAwait(true));
        receiverNameItem = new ToolStripMenuItem("Receiver name...", null, async (_, _) => await SetReceiverNameAsync().ConfigureAwait(true));
        audioOutputDeviceItem = new ToolStripMenuItem("Output device");
        audioOutputDeviceItem.DropDownOpening += (_, _) => RefreshAudioOutputDeviceMenu();
        openDataFolderItem = new ToolStripMenuItem("Open data folder", null, (_, _) => OpenPath(settings.ConfigDirectory));
        openLogFileItem = new ToolStripMenuItem("Open current log", null, (_, _) => OpenCurrentLog());
        selectRaopKeyItem = new ToolStripMenuItem("Select RAOP key file...", null, async (_, _) => await SelectRaopKeyFileAsync().ConfigureAwait(true));

        var changeDataFolderItem = new ToolStripMenuItem("Change data folder...", null, async (_, _) => await ChangeDataFolderAsync().ConfigureAwait(true));
        var exitItem = new ToolStripMenuItem("Exit", null, async (_, _) => await ExitAsync().ConfigureAwait(true));

        var menu = new ContextMenuStrip();
        menu.Items.Add(statusItem);
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(startItem);
        menu.Items.Add(stopItem);
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(receiverNameItem);
        menu.Items.Add(audioOutputDeviceItem);
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(openDataFolderItem);
        menu.Items.Add(openLogFileItem);
        menu.Items.Add(changeDataFolderItem);
        menu.Items.Add(selectRaopKeyItem);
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

        if (loadResult.Created)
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
            notifyIcon.Dispose();
            receiverHost.Dispose();
        }

        base.Dispose(disposing);
    }

    private async Task StartReceiverAsync()
    {
        await receiverHost.StartAsync(settings.ToReceiverOptions()).ConfigureAwait(true);
        if (receiverHost.State == ReceiverHostState.Faulted && !string.IsNullOrWhiteSpace(receiverHost.LastError))
        {
            ShowError("WinAirReceiver could not start.", receiverHost.LastError);
        }
    }

    private async Task StopReceiverAsync()
    {
        await receiverHost.StopAsync().ConfigureAwait(true);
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
        catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception or UnauthorizedAccessException)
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
        await receiverHost.StopAsync().ConfigureAwait(true);
        notifyIcon.Visible = false;
        ExitThread();
    }

    private void ReceiverHostStateChanged(object? sender, EventArgs e)
    {
        uiContext.Post(_ => UpdateMenu(), null);
    }

    private void UpdateMenu()
    {
        statusItem.Text = GetStatusText();
        startItem.Enabled = receiverHost.State is ReceiverHostState.Stopped or ReceiverHostState.Faulted;
        stopItem.Enabled = receiverHost.State is ReceiverHostState.Starting or ReceiverHostState.Running;
        receiverNameItem.Text = $"Receiver name: {settings.ReceiverName}";
        audioOutputDeviceItem.Text = settings.FollowDefaultAudioOutputDevice
            ? "Output device: Windows default"
            : "Output device: selected";
        openDataFolderItem.Text = $"Open data folder: {settings.ConfigDirectory}";
        openLogFileItem.Enabled = !string.IsNullOrWhiteSpace(receiverHost.LogPath);
        selectRaopKeyItem.Text = string.IsNullOrWhiteSpace(settings.RaopKeyFile)
            ? "Select RAOP key file..."
            : "Change RAOP key file...";
        notifyIcon.Text = TrimNotifyText($"WinAirReceiver - {receiverHost.State}");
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
