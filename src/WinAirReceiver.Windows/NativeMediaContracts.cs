// SPDX-License-Identifier: GPL-3.0-or-later

namespace WinAirReceiver.Windows;

internal enum MediaTransportCommand
{
    PlayPause,
    Previous,
    Next
}

internal enum SystemMediaPlaybackState
{
    Closed,
    Stopped,
    Playing,
    Faulted
}

internal enum ToastKind
{
    ReceiverFault,
    UnexpectedDisconnect,
    SenderConnected
}

internal delegate void NativeIntegrationEventLogger(
    string level,
    string eventName,
    IReadOnlyDictionary<string, object?> details);

internal sealed record NowPlayingDisplay(
    string? Title,
    string? Artist,
    string? Album,
    TimeSpan? Duration,
    TimeSpan? Position,
    string? ArtworkMimeType,
    byte[]? ArtworkBytes)
{
    public byte[]? GetArtworkBytesCopy()
    {
        return ArtworkBytes?.ToArray();
    }
}

internal interface ISystemMediaController
{
    event EventHandler<MediaTransportCommand>? CommandRequested;

    void UpdateNowPlaying(NowPlayingDisplay display, SystemMediaPlaybackState playbackState);

    void Clear();
}

internal interface IToastNotifier
{
    bool Show(ToastKind kind, string title, string message);
}
