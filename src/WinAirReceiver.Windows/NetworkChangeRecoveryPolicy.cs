// SPDX-License-Identifier: GPL-3.0-or-later

namespace WinAirReceiver.Windows;

internal static class NetworkChangeRecoveryPolicy
{
    public static bool ShouldRecover(bool receiverStartRequested, ReceiverHostState currentState)
    {
        return receiverStartRequested
            && currentState is ReceiverHostState.Running or ReceiverHostState.Stopped or ReceiverHostState.Faulted;
    }

    public static bool ShouldSkipRestartForActivePlayback(
        bool receiverStartRequested,
        ReceiverHostState currentState,
        DateTimeOffset? lastRtpDataActivityAt,
        DateTimeOffset now,
        TimeSpan activePlaybackWindow)
    {
        return receiverStartRequested
            && currentState == ReceiverHostState.Running
            && HasRecentPlayback(lastRtpDataActivityAt, now, activePlaybackWindow);
    }

    public static bool HasRecentPlayback(
        DateTimeOffset? lastRtpDataActivityAt,
        DateTimeOffset now,
        TimeSpan activePlaybackWindow)
    {
        if (lastRtpDataActivityAt is null || activePlaybackWindow <= TimeSpan.Zero)
        {
            return false;
        }

        return now - lastRtpDataActivityAt.Value <= activePlaybackWindow;
    }
}
