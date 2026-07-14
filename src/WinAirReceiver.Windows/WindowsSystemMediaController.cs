// SPDX-License-Identifier: GPL-3.0-or-later

using Windows.Media;
using Windows.Storage.Streams;

namespace WinAirReceiver.Windows;

internal sealed class NativeMediaWindow : NativeWindow, IDisposable
{
    public NativeMediaWindow()
    {
        CreateHandle(new CreateParams
        {
            Caption = "WinAirReceiver.NativeMedia"
        });
    }

    public IntPtr WindowHandle => Handle;

    public void Dispose()
    {
        DestroyHandle();
    }
}

internal sealed class WindowsSystemMediaController : ISystemMediaController, IDisposable
{
    private readonly SystemMediaTransportControls controls;
    private readonly Action<string, Exception>? failureReporter;
    private readonly NativeIntegrationEventLogger? eventLogger;
    private int failureReported;
    private bool disposed;

    private WindowsSystemMediaController(
        SystemMediaTransportControls controls,
        Action<string, Exception>? failureReporter,
        NativeIntegrationEventLogger? eventLogger)
    {
        this.controls = controls;
        this.failureReporter = failureReporter;
        this.eventLogger = eventLogger;
        controls.ButtonPressed += ControlsButtonPressed;
        controls.IsPlayEnabled = true;
        controls.IsPauseEnabled = true;
        controls.IsPreviousEnabled = true;
        controls.IsNextEnabled = true;
    }

    public event EventHandler<MediaTransportCommand>? CommandRequested;

    public static bool TryCreate(
        IntPtr windowHandle,
        Action<string, Exception>? failureReporter,
        NativeIntegrationEventLogger? eventLogger,
        out ISystemMediaController controller,
        out string? error)
    {
        if (windowHandle == IntPtr.Zero)
        {
            controller = NoopSystemMediaController.Instance;
            error = "The native media window handle was unavailable.";
            return false;
        }

        try
        {
            var controls = SystemMediaTransportControlsInterop.GetForWindow(windowHandle);
            controller = new WindowsSystemMediaController(controls, failureReporter, eventLogger);
            error = null;
            return true;
        }
        catch (Exception ex) when (ex is InvalidOperationException
            or System.Runtime.InteropServices.COMException
            or UnauthorizedAccessException
            or NotSupportedException)
        {
            controller = NoopSystemMediaController.Instance;
            error = ex.Message;
            return false;
        }
    }

    public void UpdateNowPlaying(NowPlayingDisplay display, SystemMediaPlaybackState playbackState)
    {
        if (disposed)
        {
            return;
        }

        try
        {
            controls.IsEnabled = true;
            controls.PlaybackStatus = ToWindowsPlaybackStatus(playbackState);

            var updater = controls.DisplayUpdater;
            updater.Type = MediaPlaybackType.Music;
            updater.MusicProperties.Title = display.Title ?? string.Empty;
            updater.MusicProperties.Artist = display.Artist ?? string.Empty;
            updater.MusicProperties.AlbumTitle = display.Album ?? string.Empty;
            UpdateTimeline(display);
            UpdateArtwork(updater, display.GetArtworkBytesCopy());
            eventLogger?.Invoke("information", "windows_smtc_projection_submitted", new Dictionary<string, object?>
            {
                ["playbackState"] = playbackState.ToString(),
                ["hasTitle"] = !string.IsNullOrWhiteSpace(display.Title),
                ["hasArtist"] = !string.IsNullOrWhiteSpace(display.Artist),
                ["hasAlbum"] = !string.IsNullOrWhiteSpace(display.Album),
                ["hasDuration"] = display.Duration is not null,
                ["hasPosition"] = display.Position is not null,
                ["artworkBytes"] = display.ArtworkBytes?.Length ?? 0
            });
        }
        catch (Exception ex) when (ex is InvalidOperationException
            or System.Runtime.InteropServices.COMException
            or ObjectDisposedException
            or UnauthorizedAccessException)
        {
            ReportFailure("windows_smtc_update_failed", ex);
        }
    }

    public void Clear()
    {
        if (disposed)
        {
            return;
        }

        try
        {
            controls.DisplayUpdater.ClearAll();
            controls.PlaybackStatus = MediaPlaybackStatus.Closed;
            controls.IsEnabled = false;
            eventLogger?.Invoke("information", "windows_smtc_cleared", new Dictionary<string, object?>());
        }
        catch (Exception ex) when (ex is InvalidOperationException
            or System.Runtime.InteropServices.COMException
            or ObjectDisposedException
            or UnauthorizedAccessException)
        {
            ReportFailure("windows_smtc_clear_failed", ex);
        }
    }

    public void Dispose()
    {
        if (disposed)
        {
            return;
        }

        controls.ButtonPressed -= ControlsButtonPressed;
        Clear();
        disposed = true;
    }

    private void ControlsButtonPressed(
        SystemMediaTransportControls sender,
        SystemMediaTransportControlsButtonPressedEventArgs arguments)
    {
        var command = arguments.Button switch
        {
            SystemMediaTransportControlsButton.Play or SystemMediaTransportControlsButton.Pause => MediaTransportCommand.PlayPause,
            SystemMediaTransportControlsButton.Previous => MediaTransportCommand.Previous,
            SystemMediaTransportControlsButton.Next => MediaTransportCommand.Next,
            _ => (MediaTransportCommand?)null
        };
        if (command is { } mappedCommand)
        {
            CommandRequested?.Invoke(this, mappedCommand);
        }
    }

    private void UpdateTimeline(NowPlayingDisplay display)
    {
        if (display.Duration is not { } duration || duration <= TimeSpan.Zero)
        {
            return;
        }

        var position = display.Position ?? TimeSpan.Zero;
        position = position < TimeSpan.Zero ? TimeSpan.Zero : position > duration ? duration : position;
        controls.UpdateTimelineProperties(new SystemMediaTransportControlsTimelineProperties
        {
            StartTime = TimeSpan.Zero,
            EndTime = duration,
            MinSeekTime = TimeSpan.Zero,
            MaxSeekTime = duration,
            Position = position
        });
    }

    private static void UpdateArtwork(SystemMediaTransportControlsDisplayUpdater updater, byte[]? artworkBytes)
    {
        updater.Thumbnail = null;
        if (artworkBytes is null || artworkBytes.Length == 0)
        {
            updater.Update();
            return;
        }

        using var stream = new InMemoryRandomAccessStream();
        using var writer = new DataWriter(stream);
        writer.WriteBytes(artworkBytes);
        writer.StoreAsync().AsTask().GetAwaiter().GetResult();
        stream.Seek(0);
        updater.Thumbnail = RandomAccessStreamReference.CreateFromStream(stream);
        updater.Update();
    }

    private static MediaPlaybackStatus ToWindowsPlaybackStatus(SystemMediaPlaybackState playbackState)
    {
        return playbackState switch
        {
            SystemMediaPlaybackState.Playing => MediaPlaybackStatus.Playing,
            SystemMediaPlaybackState.Stopped or SystemMediaPlaybackState.Faulted => MediaPlaybackStatus.Stopped,
            _ => MediaPlaybackStatus.Closed
        };
    }

    private void ReportFailure(string eventName, Exception exception)
    {
        if (Interlocked.Exchange(ref failureReported, 1) == 0)
        {
            failureReporter?.Invoke(eventName, exception);
        }
    }
}
