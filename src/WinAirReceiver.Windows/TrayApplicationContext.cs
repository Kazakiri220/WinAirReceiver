// SPDX-License-Identifier: GPL-3.0-or-later

using System.Diagnostics;
using WinAirReceiver.Audio;
using WinAirReceiver.Playback;

namespace WinAirReceiver.Windows;

internal sealed class TrayApplicationContext : ApplicationContext
{
    private readonly SynchronizationContext uiContext;
    private readonly WindowsReceiverSettingsStore settingsStore;
    private readonly ReceiverHost receiverHost;
    private readonly NotifyIcon notifyIcon;
    private readonly ToolStripMenuItem statusItem;
    private readonly ToolStripMenuItem nowPlayingItem;
    private readonly ToolStripMenuItem startItem;
    private readonly ToolStripMenuItem stopItem;
    private readonly ToolStripMenuItem receiverNameItem;
    private readonly ToolStripMenuItem audioOutputDeviceItem;
    private readonly ToolStripMenuItem diagnosticsItem;
    private readonly ToolStripMenuItem openDataFolderItem;
    private readonly ToolStripMenuItem openLogFileItem;
    private readonly ToolStripMenuItem selectRaopKeyItem;
    private WindowsReceiverSettings settings;
    private DiagnosticsForm? diagnosticsForm;
    private int nowPlayingRefreshPending;
    private bool exiting;

    public TrayApplicationContext()
    {
        uiContext = SynchronizationContext.Current ?? new WindowsFormsSynchronizationContext();
        settingsStore = new WindowsReceiverSettingsStore();
        var loadResult = settingsStore.LoadOrCreate();
        settings = loadResult.Settings;

        receiverHost = new ReceiverHost();
        receiverHost.StateChanged += ReceiverHostStateChanged;
        receiverHost.NowPlayingChanged += ReceiverHostNowPlayingChanged;

        statusItem = new ToolStripMenuItem { Enabled = false };
        nowPlayingItem = new ToolStripMenuItem { Enabled = false };
        startItem = new ToolStripMenuItem("Start receiver", null, async (_, _) => await StartReceiverAsync().ConfigureAwait(true));
        stopItem = new ToolStripMenuItem("Stop receiver", null, async (_, _) => await StopReceiverAsync().ConfigureAwait(true));
        receiverNameItem = new ToolStripMenuItem("Receiver name...", null, async (_, _) => await SetReceiverNameAsync().ConfigureAwait(true));
        audioOutputDeviceItem = new ToolStripMenuItem("Output device");
        audioOutputDeviceItem.DropDownOpening += (_, _) => RefreshAudioOutputDeviceMenu();
        diagnosticsItem = new ToolStripMenuItem("Diagnostics...", null, (_, _) => ShowDiagnostics());
        openDataFolderItem = new ToolStripMenuItem("Open data folder", null, (_, _) => OpenPath(settings.ConfigDirectory));
        openLogFileItem = new ToolStripMenuItem("Open current log", null, (_, _) => OpenCurrentLog());
        selectRaopKeyItem = new ToolStripMenuItem("Select RAOP key file...", null, async (_, _) => await SelectRaopKeyFileAsync().ConfigureAwait(true));

        var changeDataFolderItem = new ToolStripMenuItem("Change data folder...", null, async (_, _) => await ChangeDataFolderAsync().ConfigureAwait(true));
        var exitItem = new ToolStripMenuItem("Exit", null, async (_, _) => await ExitAsync().ConfigureAwait(true));

        var menu = new ContextMenuStrip();
        menu.Items.Add(statusItem);
        menu.Items.Add(nowPlayingItem);
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(startItem);
        menu.Items.Add(stopItem);
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(receiverNameItem);
        menu.Items.Add(audioOutputDeviceItem);
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(diagnosticsItem);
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
            diagnosticsForm?.Dispose();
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

    private void UpdateMenu()
    {
        statusItem.Text = GetStatusText();
        nowPlayingItem.Text = GetNowPlayingMenuText(receiverHost.NowPlaying);
        startItem.Enabled = receiverHost.State is ReceiverHostState.Stopped or ReceiverHostState.Faulted;
        stopItem.Enabled = receiverHost.State is ReceiverHostState.Starting or ReceiverHostState.Running;
        receiverNameItem.Text = $"Receiver name: {settings.ReceiverName}";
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
