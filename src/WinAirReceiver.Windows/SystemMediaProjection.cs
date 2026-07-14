// SPDX-License-Identifier: GPL-3.0-or-later

using WinAirReceiver.Control;
using WinAirReceiver.Playback;

namespace WinAirReceiver.Windows;

internal static class SystemMediaProjection
{
    public static NowPlayingDisplay CreateDisplay(NowPlayingState state)
    {
        return new NowPlayingDisplay(
            EmptyToNull(state.Title),
            EmptyToNull(state.Artist),
            EmptyToNull(state.Album),
            state.Progress?.Duration,
            state.Progress?.Position,
            EmptyToNull(state.ArtworkMimeType),
            state.ArtworkBytes?.ToArray());
    }

    public static SystemMediaPlaybackState CreatePlaybackState(ReceiverHostState hostState, NowPlayingState nowPlaying)
    {
        return hostState switch
        {
            ReceiverHostState.Faulted => SystemMediaPlaybackState.Faulted,
            ReceiverHostState.Running when HasPlaybackActivity(nowPlaying) => SystemMediaPlaybackState.Playing,
            ReceiverHostState.Running => SystemMediaPlaybackState.Stopped,
            _ => SystemMediaPlaybackState.Closed
        };
    }

    public static DacpRemoteCommand ToDacpCommand(MediaTransportCommand command)
    {
        return command switch
        {
            MediaTransportCommand.PlayPause => DacpRemoteCommand.PlayPause,
            MediaTransportCommand.Previous => DacpRemoteCommand.Previous,
            MediaTransportCommand.Next => DacpRemoteCommand.Next,
            _ => throw new ArgumentOutOfRangeException(nameof(command), command, "Unknown media transport command.")
        };
    }

    private static bool HasPlaybackActivity(NowPlayingState state)
    {
        return !string.IsNullOrWhiteSpace(state.Title)
            || !string.IsNullOrWhiteSpace(state.Artist)
            || !string.IsNullOrWhiteSpace(state.Album)
            || state.Progress is not null
            || state.ArtworkByteCount > 0;
    }

    private static string? EmptyToNull(string? value)
    {
        return string.IsNullOrWhiteSpace(value) ? null : value;
    }
}
