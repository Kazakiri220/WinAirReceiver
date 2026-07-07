// SPDX-License-Identifier: GPL-3.0-or-later

using System.Diagnostics;
using WinAirReceiver.Playback;

namespace WinAirReceiver.Windows;

internal sealed class DiagnosticsForm : Form
{
    private readonly ReceiverHost receiverHost;
    private readonly WindowsReceiverSettingsStore settingsStore;
    private readonly Func<WindowsReceiverSettings> getSettings;
    private readonly TextBox nowPlayingTextBox;
    private readonly PictureBox artworkPictureBox;
    private readonly TextBox statusTextBox;
    private readonly TextBox remoteControlTextBox;
    private readonly TextBox troubleshootingTextBox;
    private readonly ListView logListView;
    private byte[]? displayedArtworkBytes;
    private string? displayedArtworkMimeType;
    private ReceiverDiagnosticsSnapshot currentSnapshot;

    public DiagnosticsForm(
        ReceiverHost receiverHost,
        WindowsReceiverSettingsStore settingsStore,
        Func<WindowsReceiverSettings> getSettings)
    {
        this.receiverHost = receiverHost;
        this.settingsStore = settingsStore;
        this.getSettings = getSettings;
        currentSnapshot = CaptureSnapshot();

        Text = "WinAirReceiver Diagnostics";
        StartPosition = FormStartPosition.CenterScreen;
        MinimumSize = new Size(780, 520);
        Size = new Size(900, 620);

        var toolbar = new FlowLayoutPanel
        {
            Dock = DockStyle.Top,
            FlowDirection = FlowDirection.LeftToRight,
            Height = 42,
            Padding = new Padding(8, 8, 8, 4),
            WrapContents = false
        };

        var refreshButton = new Button { Text = "Refresh", AutoSize = true };
        refreshButton.Click += (_, _) => RefreshSnapshot();
        var exportButton = new Button { Text = "Export logs", AutoSize = true };
        exportButton.Click += (_, _) => ExportLogs();
        var openFolderButton = new Button { Text = "Open data folder", AutoSize = true };
        openFolderButton.Click += (_, _) => OpenPath(currentSnapshot.Settings.ConfigDirectory);
        var openLogButton = new Button { Text = "Open current log", AutoSize = true };
        openLogButton.Click += (_, _) => OpenCurrentLog();

        toolbar.Controls.Add(refreshButton);
        toolbar.Controls.Add(exportButton);
        toolbar.Controls.Add(openFolderButton);
        toolbar.Controls.Add(openLogButton);

        statusTextBox = CreateReadOnlyTextBox();
        nowPlayingTextBox = CreateReadOnlyTextBox();
        remoteControlTextBox = CreateReadOnlyTextBox();
        artworkPictureBox = CreateArtworkPictureBox();
        troubleshootingTextBox = CreateReadOnlyTextBox();
        logListView = CreateLogListView();

        var tabs = new TabControl
        {
            Dock = DockStyle.Fill
        };
        tabs.TabPages.Add(new TabPage("Now Playing") { Controls = { CreateNowPlayingPanel() } });
        tabs.TabPages.Add(new TabPage("Remote Control") { Controls = { remoteControlTextBox } });
        tabs.TabPages.Add(new TabPage("Status") { Controls = { statusTextBox } });
        tabs.TabPages.Add(new TabPage("Logs") { Controls = { logListView } });
        tabs.TabPages.Add(new TabPage("Troubleshooting") { Controls = { troubleshootingTextBox } });

        Controls.Add(tabs);
        Controls.Add(toolbar);
        RefreshSnapshot();
    }

    public void RefreshSnapshot()
    {
        currentSnapshot = CaptureSnapshot();
        RefreshNowPlayingControls(currentSnapshot.NowPlaying);
        statusTextBox.Text = ReceiverDiagnostics.FormatSummary(currentSnapshot);
        remoteControlTextBox.Text = ReceiverDiagnostics.FormatRemoteControl(currentSnapshot.RemoteControl);
        troubleshootingTextBox.Text = ReceiverDiagnostics.FormatTroubleshootingHints(currentSnapshot);
        RefreshLogList();
    }

    public void RefreshNowPlaying()
    {
        var nowPlaying = receiverHost.NowPlaying;
        currentSnapshot = currentSnapshot with { NowPlaying = nowPlaying };
        RefreshNowPlayingControls(nowPlaying);
        statusTextBox.Text = ReceiverDiagnostics.FormatSummary(currentSnapshot);
    }

    protected override void OnShown(EventArgs e)
    {
        base.OnShown(e);
        RefreshSnapshot();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            artworkPictureBox.Image?.Dispose();
        }

        base.Dispose(disposing);
    }

    private ReceiverDiagnosticsSnapshot CaptureSnapshot()
    {
        return ReceiverDiagnostics.Capture(receiverHost, getSettings(), settingsStore.SettingsPath);
    }

    private static TextBox CreateReadOnlyTextBox()
    {
        return new TextBox
        {
            BorderStyle = BorderStyle.None,
            Dock = DockStyle.Fill,
            Font = new Font(FontFamily.GenericMonospace, 9),
            Multiline = true,
            ReadOnly = true,
            ScrollBars = ScrollBars.Both,
            WordWrap = false
        };
    }

    private static PictureBox CreateArtworkPictureBox()
    {
        return new PictureBox
        {
            BackColor = SystemColors.Control,
            Dock = DockStyle.Fill,
            SizeMode = PictureBoxSizeMode.Zoom
        };
    }

    private System.Windows.Forms.Control CreateNowPlayingPanel()
    {
        var panel = new TableLayoutPanel
        {
            ColumnCount = 2,
            Dock = DockStyle.Fill,
            Padding = new Padding(8)
        };

        panel.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 260));
        panel.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        panel.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        panel.Controls.Add(artworkPictureBox, 0, 0);
        panel.Controls.Add(nowPlayingTextBox, 1, 0);
        return panel;
    }

    private static ListView CreateLogListView()
    {
        var listView = new ListView
        {
            Dock = DockStyle.Fill,
            FullRowSelect = true,
            GridLines = true,
            View = View.Details
        };
        listView.Columns.Add("Name", 330);
        listView.Columns.Add("Size", 110);
        listView.Columns.Add("Modified", 190);
        listView.Columns.Add("Path", 480);
        listView.DoubleClick += (_, _) =>
        {
            if (listView.SelectedItems.Count == 1 && listView.SelectedItems[0].Tag is string path)
            {
                OpenPath(path);
            }
        };
        return listView;
    }

    private void RefreshNowPlayingControls(NowPlayingState state)
    {
        nowPlayingTextBox.Text = ReceiverDiagnostics.FormatNowPlaying(state);
        RefreshArtwork(state);
    }

    private void RefreshArtwork(NowPlayingState state)
    {
        if (ArtworkMatchesDisplayed(state))
        {
            return;
        }

        Image? image = null;
        if (state.ArtworkBytes is { Length: > 0 })
        {
            try
            {
                using var stream = new MemoryStream(state.ArtworkBytes);
                using var loaded = Image.FromStream(stream);
                image = new Bitmap(loaded);
            }
            catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or OutOfMemoryException)
            {
                image = null;
            }
        }

        var previous = artworkPictureBox.Image;
        artworkPictureBox.Image = image;
        previous?.Dispose();
        displayedArtworkMimeType = state.ArtworkMimeType;
        displayedArtworkBytes = state.ArtworkBytes?.ToArray();
    }

    private bool ArtworkMatchesDisplayed(NowPlayingState state)
    {
        if (!string.Equals(displayedArtworkMimeType, state.ArtworkMimeType, StringComparison.Ordinal))
        {
            return false;
        }

        if (displayedArtworkBytes is null || displayedArtworkBytes.Length == 0)
        {
            return state.ArtworkBytes is null || state.ArtworkBytes.Length == 0;
        }

        return state.ArtworkBytes is { } bytes && displayedArtworkBytes.SequenceEqual(bytes);
    }

    private void RefreshLogList()
    {
        logListView.Items.Clear();
        if (!Directory.Exists(currentSnapshot.Settings.ConfigDirectory))
        {
            return;
        }

        foreach (var file in Directory.EnumerateFiles(currentSnapshot.Settings.ConfigDirectory, "winaireceiver-*.jsonl")
                     .Select(static p => new FileInfo(p))
                     .OrderByDescending(static f => f.LastWriteTimeUtc))
        {
            var item = new ListViewItem(file.Name)
            {
                Tag = file.FullName
            };
            item.SubItems.Add(FormatBytes(file.Length));
            item.SubItems.Add(file.LastWriteTime.ToString("yyyy-MM-dd HH:mm:ss"));
            item.SubItems.Add(file.FullName);
            logListView.Items.Add(item);
        }
    }

    private void ExportLogs()
    {
        RefreshSnapshot();
        using var dialog = new SaveFileDialog
        {
            AddExtension = true,
            DefaultExt = "zip",
            FileName = $"winaireceiver-diagnostics-{DateTimeOffset.Now:yyyyMMdd-HHmmss}.zip",
            Filter = "Zip files (*.zip)|*.zip|All files (*.*)|*.*",
            InitialDirectory = Directory.Exists(currentSnapshot.Settings.ConfigDirectory)
                ? currentSnapshot.Settings.ConfigDirectory
                : Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory),
            OverwritePrompt = true,
            Title = "Export WinAirReceiver diagnostics"
        };

        if (dialog.ShowDialog(this) != DialogResult.OK)
        {
            return;
        }

        try
        {
            DiagnosticsLogExporter.Export(dialog.FileName, currentSnapshot);
            MessageBox.Show(this, "Diagnostics export complete.", "WinAirReceiver", MessageBoxButtons.OK, MessageBoxIcon.Information);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            MessageBox.Show(this, ex.Message, "WinAirReceiver", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    private void OpenCurrentLog()
    {
        RefreshSnapshot();
        if (!string.IsNullOrWhiteSpace(currentSnapshot.LogPath) && File.Exists(currentSnapshot.LogPath))
        {
            OpenPath(currentSnapshot.LogPath);
            return;
        }

        OpenPath(currentSnapshot.Settings.ConfigDirectory);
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
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            MessageBox.Show(ex.Message, "WinAirReceiver", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    private static string FormatBytes(long bytes)
    {
        string[] units = ["B", "KB", "MB", "GB"];
        var value = (double)bytes;
        var unitIndex = 0;
        while (value >= 1024 && unitIndex < units.Length - 1)
        {
            value /= 1024;
            unitIndex++;
        }

        return string.Create(System.Globalization.CultureInfo.InvariantCulture, $"{value:0.##} {units[unitIndex]}");
    }
}
