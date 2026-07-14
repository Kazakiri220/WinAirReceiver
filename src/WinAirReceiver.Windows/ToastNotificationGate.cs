// SPDX-License-Identifier: GPL-3.0-or-later

namespace WinAirReceiver.Windows;

internal sealed record ToastNotificationPreferences(
    bool ReceiverFaultEnabled = true,
    bool UnexpectedDisconnectEnabled = true,
    bool SenderConnectedEnabled = false);

internal sealed class ToastNotificationGate(
    TimeSpan debounceWindow,
    TimeSpan disconnectThreshold,
    ToastNotificationPreferences preferences)
{
    private ToastKind? lastShownKind;
    private DateTimeOffset? lastShownAt;

    public static ToastNotificationGate CreateDefault(ToastNotificationPreferences? preferences = null)
    {
        return new ToastNotificationGate(
            TimeSpan.FromSeconds(30),
            TimeSpan.FromSeconds(10),
            preferences ?? new ToastNotificationPreferences());
    }

    public bool ShouldShow(ToastKind kind, DateTimeOffset now, TimeSpan? connectionDuration = null)
    {
        if (!IsEnabled(kind, connectionDuration))
        {
            return false;
        }

        if (lastShownKind == kind
            && lastShownAt is { } previous
            && now - previous < debounceWindow)
        {
            return false;
        }

        lastShownKind = kind;
        lastShownAt = now;
        return true;
    }

    private bool IsEnabled(ToastKind kind, TimeSpan? connectionDuration)
    {
        return kind switch
        {
            ToastKind.ReceiverFault => preferences.ReceiverFaultEnabled,
            ToastKind.UnexpectedDisconnect => preferences.UnexpectedDisconnectEnabled
                && connectionDuration is { } duration
                && duration >= disconnectThreshold,
            ToastKind.SenderConnected => preferences.SenderConnectedEnabled,
            _ => false
        };
    }
}
