// SPDX-License-Identifier: GPL-3.0-or-later

using WinAirReceiver.Control;

namespace WinAirReceiver.Windows;

internal sealed class ToastNotificationCoordinator(
    IToastNotifier notifier,
    ToastNotificationGate gate,
    NativeIntegrationEventLogger? eventLogger = null)
{
    private ReceiverHostState? previousState;
    private bool previousSenderConnected;
    private DateTimeOffset? senderConnectedAt;

    public void Refresh(
        ReceiverHostState hostState,
        DacpRemoteControlStatus remoteControlStatus,
        string? lastError,
        DateTimeOffset now)
    {
        var senderConnected = remoteControlStatus.HasSession;
        if (hostState == ReceiverHostState.Faulted && previousState != ReceiverHostState.Faulted)
        {
            ShowIfAllowed(
                ToastKind.ReceiverFault,
                now,
                "WinAirReceiver faulted",
                "The receiver stopped because of an error. Open Diagnostics for details.");
        }

        if (hostState == ReceiverHostState.Running && senderConnected && !previousSenderConnected)
        {
            senderConnectedAt = now;
            ShowIfAllowed(
                ToastKind.SenderConnected,
                now,
                "Sender connected",
                "An AirPlay sender connected to WinAirReceiver.");
        }

        if (hostState == ReceiverHostState.Running && !senderConnected && previousSenderConnected)
        {
            TimeSpan? duration = senderConnectedAt is null ? null : now - senderConnectedAt.Value;
            ShowIfAllowed(
                ToastKind.UnexpectedDisconnect,
                now,
                "Sender disconnected",
                "The AirPlay sender disconnected unexpectedly.",
                duration);
            senderConnectedAt = null;
        }

        if (hostState != ReceiverHostState.Running)
        {
            senderConnectedAt = null;
        }

        previousState = hostState;
        previousSenderConnected = hostState == ReceiverHostState.Running && senderConnected;
    }

    private void ShowIfAllowed(
        ToastKind kind,
        DateTimeOffset now,
        string title,
        string message,
        TimeSpan? connectionDuration = null)
    {
        if (gate.ShouldShow(kind, now, connectionDuration))
        {
            var submitted = notifier.Show(kind, title, message);
            eventLogger?.Invoke(
                "information",
                submitted ? "windows_toast_submitted" : "windows_toast_not_submitted",
                new Dictionary<string, object?>
                {
                    ["kind"] = kind.ToString(),
                    ["connectionDurationSeconds"] = connectionDuration?.TotalSeconds
                });
        }
    }
}
