// SPDX-License-Identifier: GPL-3.0-or-later

using System.Net;
using WinAirReceiver.Playback;

namespace WinAirReceiver.Windows;

internal enum ReceiverUiVisualState
{
    Idle,
    Waiting,
    Playing,
    Fault
}

internal sealed record ReceiverUiSnapshot(
    ReceiverUiVisualState VisualState,
    string StatusText,
    string NowPlayingText,
    string NotifyText);

internal static class ReceiverUiState
{
    public static ReceiverUiSnapshot Project(
        ReceiverHostState hostState,
        NowPlayingState nowPlaying,
        IPAddress? localAddress,
        string? lastError)
    {
        var visualState = GetVisualState(hostState, nowPlaying);
        var nowPlayingText = HasNowPlayingMetadata(nowPlaying)
            ? $"Now playing: {GetTrackDisplayText(nowPlaying)}"
            : "Now playing: (waiting for metadata)";
        return new ReceiverUiSnapshot(
            visualState,
            GetStatusText(hostState, localAddress, lastError),
            nowPlayingText,
            TrimNotifyText(GetNotifyText(visualState, nowPlaying)));
    }

    private static ReceiverUiVisualState GetVisualState(ReceiverHostState hostState, NowPlayingState nowPlaying)
    {
        return hostState switch
        {
            ReceiverHostState.Faulted => ReceiverUiVisualState.Fault,
            ReceiverHostState.Running when HasNowPlayingActivity(nowPlaying) => ReceiverUiVisualState.Playing,
            ReceiverHostState.Running => ReceiverUiVisualState.Waiting,
            _ => ReceiverUiVisualState.Idle
        };
    }

    private static string GetStatusText(ReceiverHostState hostState, IPAddress? localAddress, string? lastError)
    {
        return hostState switch
        {
            ReceiverHostState.Running when localAddress is not null => $"Status: running on {localAddress}",
            ReceiverHostState.Faulted when !string.IsNullOrWhiteSpace(lastError) => $"Status: failed - {lastError}",
            _ => $"Status: {hostState.ToString().ToLowerInvariant()}"
        };
    }

    private static string GetNotifyText(ReceiverUiVisualState visualState, NowPlayingState nowPlaying)
    {
        if (visualState == ReceiverUiVisualState.Playing && HasNowPlayingMetadata(nowPlaying))
        {
            return $"WinAirReceiver - {GetTrackDisplayText(nowPlaying)}";
        }

        return visualState switch
        {
            ReceiverUiVisualState.Waiting => "WinAirReceiver - waiting for sender",
            ReceiverUiVisualState.Playing => "WinAirReceiver - playing",
            ReceiverUiVisualState.Fault => "WinAirReceiver - faulted",
            _ => "WinAirReceiver - stopped"
        };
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

    private static bool HasNowPlayingActivity(NowPlayingState nowPlaying)
    {
        return HasNowPlayingMetadata(nowPlaying)
            || nowPlaying.Progress is not null
            || nowPlaying.Volume is not null
            || nowPlaying.ArtworkByteCount > 0;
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
}
