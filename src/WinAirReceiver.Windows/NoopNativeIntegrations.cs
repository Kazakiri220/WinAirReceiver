// SPDX-License-Identifier: GPL-3.0-or-later

namespace WinAirReceiver.Windows;

internal sealed class NoopSystemMediaController : ISystemMediaController
{
    public static NoopSystemMediaController Instance { get; } = new();

    public event EventHandler<MediaTransportCommand>? CommandRequested
    {
        add { }
        remove { }
    }

    private NoopSystemMediaController()
    {
    }

    public void UpdateNowPlaying(NowPlayingDisplay display, SystemMediaPlaybackState playbackState)
    {
    }

    public void Clear()
    {
    }
}

internal sealed class NoopToastNotifier : IToastNotifier
{
    public static NoopToastNotifier Instance { get; } = new();

    private NoopToastNotifier()
    {
    }

    public bool Show(ToastKind kind, string title, string message)
    {
        return false;
    }
}
