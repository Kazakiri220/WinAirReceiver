// SPDX-License-Identifier: GPL-3.0-or-later

using WinAirReceiver.Control;
using WinAirReceiver.Playback;

namespace WinAirReceiver.Windows;

internal sealed class NowPlayingForm : Form
{
    private readonly Func<Task> playPauseAsync;
    private readonly Func<Task> previousAsync;
    private readonly Func<Task> nextAsync;
    private readonly PictureBox artworkBox;
    private readonly Label titleLabel;
    private readonly Label artistLabel;
    private readonly Label albumLabel;
    private readonly Label progressLabel;
    private readonly Label volumeLabel;
    private readonly ProgressBar progressBar;
    private readonly Button playPauseButton;
    private readonly Button previousButton;
    private readonly Button nextButton;
    private Image? currentArtwork;
    private int artworkDecodeVersion;
    private bool allowClose;

    public NowPlayingForm(
        Func<DacpRemoteCommand, Task> sendRemoteCommandAsync)
    {
        playPauseAsync = () => sendRemoteCommandAsync(DacpRemoteCommand.PlayPause);
        previousAsync = () => sendRemoteCommandAsync(DacpRemoteCommand.Previous);
        nextAsync = () => sendRemoteCommandAsync(DacpRemoteCommand.Next);

        Text = "WinAirReceiver Now Playing";
        StartPosition = FormStartPosition.CenterScreen;
        MinimumSize = new Size(520, 300);
        Size = new Size(640, 360);
        ShowInTaskbar = true;

        artworkBox = new PictureBox
        {
            BackColor = Color.FromArgb(32, 32, 32),
            Dock = DockStyle.Fill,
            SizeMode = PictureBoxSizeMode.Zoom
        };

        titleLabel = CreateLabel("Waiting for playback", 15, FontStyle.Bold);
        artistLabel = CreateLabel(string.Empty, 11, FontStyle.Regular);
        albumLabel = CreateLabel(string.Empty, 10, FontStyle.Regular);
        progressLabel = CreateLabel("0:00 / 0:00", 9, FontStyle.Regular);
        volumeLabel = CreateLabel("Volume: --", 9, FontStyle.Regular);
        progressBar = new ProgressBar
        {
            Dock = DockStyle.Top,
            Height = 18,
            Maximum = 1000,
            Style = ProgressBarStyle.Continuous
        };

        previousButton = CreateButton("Previous", async () => await previousAsync().ConfigureAwait(true));
        playPauseButton = CreateButton("Play/Pause", async () => await playPauseAsync().ConfigureAwait(true));
        nextButton = CreateButton("Next", async () => await nextAsync().ConfigureAwait(true));

        var controls = new FlowLayoutPanel
        {
            Dock = DockStyle.Top,
            Height = 42,
            FlowDirection = FlowDirection.LeftToRight,
            WrapContents = false
        };
        controls.Controls.Add(previousButton);
        controls.Controls.Add(playPauseButton);
        controls.Controls.Add(nextButton);

        var details = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 7,
            Padding = new Padding(14, 10, 14, 10)
        };
        details.RowStyles.Add(new RowStyle(SizeType.Absolute, 44));
        details.RowStyles.Add(new RowStyle(SizeType.Absolute, 30));
        details.RowStyles.Add(new RowStyle(SizeType.Absolute, 28));
        details.RowStyles.Add(new RowStyle(SizeType.Absolute, 26));
        details.RowStyles.Add(new RowStyle(SizeType.Absolute, 24));
        details.RowStyles.Add(new RowStyle(SizeType.Absolute, 32));
        details.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        details.Controls.Add(titleLabel, 0, 0);
        details.Controls.Add(artistLabel, 0, 1);
        details.Controls.Add(albumLabel, 0, 2);
        details.Controls.Add(progressLabel, 0, 3);
        details.Controls.Add(volumeLabel, 0, 4);
        details.Controls.Add(progressBar, 0, 5);
        details.Controls.Add(controls, 0, 6);

        var layout = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 2,
            RowCount = 1
        };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 240));
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        layout.Controls.Add(artworkBox, 0, 0);
        layout.Controls.Add(details, 1, 0);
        Controls.Add(layout);
    }

    public void RefreshState(NowPlayingState state, bool remoteControlAvailable)
    {
        if (InvokeRequired)
        {
            BeginInvoke(() => RefreshState(state, remoteControlAvailable));
            return;
        }

        titleLabel.Text = FirstNonEmpty(state.Title, "Waiting for playback");
        artistLabel.Text = FirstNonEmpty(state.Artist, string.Empty);
        albumLabel.Text = FirstNonEmpty(state.Album, string.Empty);
        progressLabel.Text = FormatProgress(state.Progress);
        volumeLabel.Text = FormatVolume(state.Volume);
        UpdateProgressBar(state.Progress);
        previousButton.Enabled = remoteControlAvailable;
        playPauseButton.Enabled = remoteControlAvailable;
        nextButton.Enabled = remoteControlAvailable;
        UpdateArtworkAsync(state.ArtworkBytes);
    }

    public void CloseForExit()
    {
        allowClose = true;
        Close();
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        if (!allowClose && e.CloseReason == CloseReason.UserClosing)
        {
            e.Cancel = true;
            Hide();
            return;
        }

        base.OnFormClosing(e);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            currentArtwork?.Dispose();
        }

        base.Dispose(disposing);
    }

    private async void UpdateArtworkAsync(byte[]? artworkBytes)
    {
        var version = Interlocked.Increment(ref artworkDecodeVersion);
        if (artworkBytes is null || artworkBytes.Length == 0)
        {
            SetArtwork(null, version);
            return;
        }

        var bytes = artworkBytes.ToArray();
        Image? decoded = null;
        try
        {
            decoded = await Task.Run(() => DecodeArtwork(bytes)).ConfigureAwait(true);
            SetArtwork(decoded, version);
            decoded = null;
        }
        catch (Exception ex) when (ex is ArgumentException or IOException or OutOfMemoryException)
        {
            SetArtwork(null, version);
        }
        finally
        {
            decoded?.Dispose();
        }
    }

    private void SetArtwork(Image? image, int version)
    {
        if (version != artworkDecodeVersion)
        {
            image?.Dispose();
            return;
        }

        var previous = currentArtwork;
        currentArtwork = image;
        artworkBox.Image = currentArtwork;
        previous?.Dispose();
    }

    private static Image DecodeArtwork(byte[] bytes)
    {
        using var stream = new MemoryStream(bytes);
        using var source = Image.FromStream(stream);
        return new Bitmap(source);
    }

    private static Label CreateLabel(string text, float size, FontStyle style)
    {
        var fontFamily = SystemFonts.MessageBoxFont?.FontFamily ?? FontFamily.GenericSansSerif;
        return new Label
        {
            AutoEllipsis = true,
            Dock = DockStyle.Fill,
            Font = new Font(fontFamily, size, style),
            Text = text,
            TextAlign = ContentAlignment.MiddleLeft
        };
    }

    private static Button CreateButton(string text, Func<Task> action)
    {
        var button = new Button
        {
            AutoSize = true,
            Height = 32,
            Text = text,
            UseVisualStyleBackColor = true
        };
        button.Click += async (_, _) => await action().ConfigureAwait(true);
        return button;
    }

    private static string FirstNonEmpty(string? value, string fallback)
    {
        return string.IsNullOrWhiteSpace(value) ? fallback : value;
    }

    private static string FormatProgress(NowPlayingProgress? progress)
    {
        return progress is null
            ? "0:00 / 0:00"
            : $"{FormatTime(progress.Position)} / {FormatTime(progress.Duration)}";
    }

    private static string FormatVolume(NowPlayingVolume? volume)
    {
        if (volume is null)
        {
            return "Volume: --";
        }

        var muted = volume.Muted == true ? " muted" : string.Empty;
        return volume.Decibels is null
            ? $"Volume:{muted}"
            : $"Volume: {volume.Decibels.Value:0.#} dB{muted}";
    }

    private void UpdateProgressBar(NowPlayingProgress? progress)
    {
        if (progress is null || progress.Duration <= TimeSpan.Zero)
        {
            progressBar.Value = 0;
            return;
        }

        var ratio = Math.Clamp(progress.Position.TotalSeconds / progress.Duration.TotalSeconds, 0, 1);
        progressBar.Value = (int)Math.Round(ratio * progressBar.Maximum);
    }

    private static string FormatTime(TimeSpan value)
    {
        return value.TotalHours >= 1
            ? $"{(int)value.TotalHours}:{value.Minutes:00}:{value.Seconds:00}"
            : $"{(int)value.TotalMinutes}:{value.Seconds:00}";
    }
}
