// SPDX-License-Identifier: GPL-3.0-or-later

using System.Diagnostics;
using WinAirReceiver.Diagnostics;
using WinAirReceiver.Playback;

namespace WinAirReceiver.Windows;

internal sealed class DiagnosticsForm : Form
{
    private readonly ReceiverHost receiverHost;
    private readonly WindowsReceiverSettingsStore settingsStore;
    private readonly Func<WindowsReceiverSettings> getSettings;
    private readonly Func<NotificationRegistrationState> getNotificationRegistration;
    private readonly TextBox nowPlayingTextBox;
    private readonly PictureBox artworkPictureBox;
    private readonly TextBox statusTextBox;
    private readonly TextBox remoteControlTextBox;
    private readonly TextBox troubleshootingTextBox;
    private readonly ListView logListView;
    private readonly PipelineMetricsSparklinePanel pipelineMetricsPanel;
    private readonly System.Windows.Forms.Timer metricsRefreshTimer;
    private byte[]? displayedArtworkBytes;
    private string? displayedArtworkMimeType;
    private ReceiverDiagnosticsSnapshot currentSnapshot;

    public DiagnosticsForm(
        ReceiverHost receiverHost,
        WindowsReceiverSettingsStore settingsStore,
        Func<WindowsReceiverSettings> getSettings,
        Func<NotificationRegistrationState>? getNotificationRegistration = null)
    {
        this.receiverHost = receiverHost;
        this.settingsStore = settingsStore;
        this.getSettings = getSettings;
        this.getNotificationRegistration = getNotificationRegistration
            ?? (() => NotificationRegistrationState.NotAttempted(portableMode: false, portableReason: null));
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
        var discoveryButton = new Button { Text = "Check discovery", AutoSize = true };
        discoveryButton.Click += (_, _) => RefreshSnapshot();
        var firewallRepairButton = new Button { Text = "Repair firewall", AutoSize = true };
        firewallRepairButton.Click += (_, _) => RepairFirewall();

        toolbar.Controls.Add(refreshButton);
        toolbar.Controls.Add(discoveryButton);
        toolbar.Controls.Add(firewallRepairButton);
        toolbar.Controls.Add(exportButton);
        toolbar.Controls.Add(openFolderButton);
        toolbar.Controls.Add(openLogButton);

        statusTextBox = CreateReadOnlyTextBox();
        nowPlayingTextBox = CreateReadOnlyTextBox();
        remoteControlTextBox = CreateReadOnlyTextBox();
        artworkPictureBox = CreateArtworkPictureBox();
        troubleshootingTextBox = CreateReadOnlyTextBox();
        logListView = CreateLogListView();
        pipelineMetricsPanel = new PipelineMetricsSparklinePanel { Dock = DockStyle.Fill };
        metricsRefreshTimer = new System.Windows.Forms.Timer { Interval = 1000 };
        metricsRefreshTimer.Tick += (_, _) => RefreshPipelineMetrics();

        var tabs = new TabControl
        {
            Dock = DockStyle.Fill
        };
        tabs.TabPages.Add(new TabPage("Now Playing") { Controls = { CreateNowPlayingPanel() } });
        tabs.TabPages.Add(new TabPage("Remote Control") { Controls = { remoteControlTextBox } });
        tabs.TabPages.Add(new TabPage("Metrics") { Controls = { pipelineMetricsPanel } });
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
        pipelineMetricsPanel.SetMetrics(currentSnapshot.PipelineMetrics, currentSnapshot.PipelineMetricsHistory);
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

    private void RefreshPipelineMetrics()
    {
        var metrics = receiverHost.CapturePipelineMetrics();
        var history = receiverHost.GetPipelineMetricsHistory();
        currentSnapshot = currentSnapshot with
        {
            PipelineMetrics = metrics,
            PipelineMetricsHistory = history
        };
        pipelineMetricsPanel.SetMetrics(metrics, history);
    }

    protected override void OnShown(EventArgs e)
    {
        base.OnShown(e);
        RefreshSnapshot();
        metricsRefreshTimer.Start();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            metricsRefreshTimer.Stop();
            metricsRefreshTimer.Dispose();
            artworkPictureBox.Image?.Dispose();
        }

        base.Dispose(disposing);
    }

    private ReceiverDiagnosticsSnapshot CaptureSnapshot()
    {
        return ReceiverDiagnostics.Capture(
            receiverHost,
            getSettings(),
            settingsStore.SettingsPath,
            getNotificationRegistration());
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

    private void RepairFirewall()
    {
        try
        {
            FirewallRepairCommand.LaunchElevatedRepairForCurrentExe();
            MessageBox.Show(this, "Windows will ask for permission to add a private-network firewall rule.", "WinAirReceiver", MessageBoxButtons.OK, MessageBoxIcon.Information);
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

internal sealed class PipelineMetricsSparklinePanel : Panel
{
    private static readonly SeriesDefinition[] Series =
    [
        new("Packets received", Color.FromArgb(27, 94, 32), static snapshot => snapshot.PacketsReceived, static value => value.ToString(System.Globalization.CultureInfo.InvariantCulture)),
        new("Packets lost", Color.FromArgb(183, 28, 28), static snapshot => snapshot.PacketsLost, static value => value.ToString(System.Globalization.CultureInfo.InvariantCulture)),
        new("Jitter", Color.FromArgb(21, 101, 192), static snapshot => snapshot.JitterMilliseconds, static value => string.Create(System.Globalization.CultureInfo.InvariantCulture, $"{value:0.###} ms")),
        new("Buffer occupancy", Color.FromArgb(123, 31, 162), static snapshot => snapshot.BufferOccupancyFrames, static value => string.Create(System.Globalization.CultureInfo.InvariantCulture, $"{value:0} frames")),
        new("Decode errors", Color.FromArgb(230, 81, 0), static snapshot => snapshot.DecodeErrors, static value => value.ToString(System.Globalization.CultureInfo.InvariantCulture)),
        new("Underruns", Color.FromArgb(109, 76, 65), static snapshot => snapshot.Underruns, static value => value.ToString(System.Globalization.CultureInfo.InvariantCulture))
    ];

    private PipelineMetricsSnapshot current = new(DateTimeOffset.UtcNow, 0, 0, null, null, 0, 0);
    private IReadOnlyList<PipelineMetricsSnapshot> history = Array.Empty<PipelineMetricsSnapshot>();

    public PipelineMetricsSparklinePanel()
    {
        DoubleBuffered = true;
        ResizeRedraw = true;
        Padding = new Padding(8);
        BackColor = SystemColors.Window;
    }

    public void SetMetrics(PipelineMetricsSnapshot snapshot, IReadOnlyList<PipelineMetricsSnapshot> samples)
    {
        current = snapshot;
        history = samples.ToArray();
        Invalidate();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);

        var bounds = Rectangle.Inflate(ClientRectangle, -Padding.Left, -Padding.Top);
        if (bounds.Width <= 0 || bounds.Height <= 0)
        {
            return;
        }

        var rowHeight = Math.Max(42, bounds.Height / Series.Length);
        for (var index = 0; index < Series.Length; index++)
        {
            var row = new Rectangle(bounds.Left, bounds.Top + (index * rowHeight), bounds.Width, Math.Min(rowHeight, bounds.Bottom - (bounds.Top + (index * rowHeight))));
            if (row.Height <= 0)
            {
                break;
            }

            DrawSeries(e.Graphics, row, Series[index]);
        }
    }

    private void DrawSeries(Graphics graphics, Rectangle row, SeriesDefinition definition)
    {
        const int labelWidth = 152;
        var plot = Rectangle.FromLTRB(row.Left + labelWidth, row.Top + 7, row.Right - 8, row.Bottom - 9);
        if (plot.Width <= 1 || plot.Height <= 1)
        {
            return;
        }

        TextRenderer.DrawText(
            graphics,
            definition.Label,
            SystemFonts.MessageBoxFont,
            new Rectangle(row.Left, row.Top + 6, labelWidth - 8, 18),
            SystemColors.ControlText,
            TextFormatFlags.EndEllipsis | TextFormatFlags.NoPadding);

        var currentValue = definition.GetValue(current);
        var valueText = currentValue.HasValue ? definition.FormatValue(currentValue.Value) : "not available";
        TextRenderer.DrawText(
            graphics,
            valueText,
            SystemFonts.MessageBoxFont,
            new Rectangle(row.Left, row.Top + 24, labelWidth - 8, 18),
            SystemColors.GrayText,
            TextFormatFlags.EndEllipsis | TextFormatFlags.NoPadding);

        using var gridPen = new Pen(Color.FromArgb(220, SystemColors.ControlDark), 1);
        graphics.DrawLine(gridPen, plot.Left, plot.Bottom, plot.Right, plot.Bottom);
        graphics.DrawLine(gridPen, plot.Left, plot.Top, plot.Left, plot.Bottom);

        var hasValue = false;
        var minimum = double.PositiveInfinity;
        var maximum = double.NegativeInfinity;
        foreach (var sample in history)
        {
            var value = definition.GetValue(sample);
            if (!value.HasValue)
            {
                continue;
            }

            hasValue = true;
            minimum = Math.Min(minimum, value.Value);
            maximum = Math.Max(maximum, value.Value);
        }

        if (!hasValue)
        {
            TextRenderer.DrawText(
                graphics,
                "Waiting for samples",
                SystemFonts.MessageBoxFont,
                plot,
                SystemColors.GrayText,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
            return;
        }

        if (Math.Abs(maximum - minimum) < double.Epsilon)
        {
            minimum = Math.Min(0, minimum);
            maximum = Math.Max(1, maximum);
        }

        using var linePen = new Pen(definition.Color, 1.5f);
        using var pointBrush = new SolidBrush(definition.Color);
        PointF? previousPoint = null;
        var sampleCount = history.Count;
        for (var index = 0; index < sampleCount; index++)
        {
            var value = definition.GetValue(history[index]);
            if (!value.HasValue)
            {
                previousPoint = null;
                continue;
            }

            var x = sampleCount == 1
                ? plot.Left
                : plot.Left + ((float)index / (sampleCount - 1) * plot.Width);
            var normalized = (value.Value - minimum) / (maximum - minimum);
            var y = plot.Bottom - ((float)normalized * plot.Height);
            var point = new PointF(x, y);
            if (previousPoint.HasValue)
            {
                graphics.DrawLine(linePen, previousPoint.Value, point);
            }
            else
            {
                graphics.FillEllipse(pointBrush, point.X - 1.5f, point.Y - 1.5f, 3, 3);
            }

            previousPoint = point;
        }
    }

    private sealed record SeriesDefinition(
        string Label,
        Color Color,
        Func<PipelineMetricsSnapshot, double?> GetValue,
        Func<double, string> FormatValue);
}
