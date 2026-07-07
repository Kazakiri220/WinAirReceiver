// SPDX-License-Identifier: GPL-3.0-or-later

using System.Net.NetworkInformation;

namespace WinAirReceiver.Windows;

internal sealed class NetworkChangeRecoveryService : IDisposable
{
    public static readonly TimeSpan DefaultDebounceDelay = TimeSpan.FromSeconds(5);

    private readonly object gate = new();
    private readonly TimeSpan debounceDelay;
    private readonly bool subscribedToSystemEvents;
    private readonly System.Threading.Timer timer;
    private int pendingChangeCount;
    private string? lastReason;
    private bool disposed;

    public NetworkChangeRecoveryService(
        TimeSpan? debounceDelay = null,
        bool subscribeToSystemEvents = true)
    {
        this.debounceDelay = debounceDelay ?? DefaultDebounceDelay;
        subscribedToSystemEvents = subscribeToSystemEvents;
        timer = new System.Threading.Timer(TimerElapsed);

        if (subscribedToSystemEvents)
        {
            NetworkChange.NetworkAddressChanged += NetworkAddressChanged;
            NetworkChange.NetworkAvailabilityChanged += NetworkAvailabilityChanged;
        }
    }

    public event EventHandler<NetworkChangeRecoveryRequest>? RecoveryRequested;

    internal void NotifyNetworkChangedForTest(string reason)
    {
        ScheduleRecovery(reason);
    }

    public void Dispose()
    {
        lock (gate)
        {
            if (disposed)
            {
                return;
            }

            disposed = true;
            pendingChangeCount = 0;
            lastReason = null;
        }

        if (subscribedToSystemEvents)
        {
            NetworkChange.NetworkAddressChanged -= NetworkAddressChanged;
            NetworkChange.NetworkAvailabilityChanged -= NetworkAvailabilityChanged;
        }

        timer.Dispose();
    }

    private void NetworkAddressChanged(object? sender, EventArgs eventArgs)
    {
        ScheduleRecovery("address_changed");
    }

    private void NetworkAvailabilityChanged(object? sender, NetworkAvailabilityEventArgs eventArgs)
    {
        ScheduleRecovery(eventArgs.IsAvailable ? "network_available" : "network_unavailable");
    }

    private void ScheduleRecovery(string reason)
    {
        lock (gate)
        {
            if (disposed)
            {
                return;
            }

            pendingChangeCount++;
            lastReason = string.IsNullOrWhiteSpace(reason) ? "network_changed" : reason;
            timer.Change(debounceDelay, Timeout.InfiniteTimeSpan);
        }
    }

    private void TimerElapsed(object? state)
    {
        NetworkChangeRecoveryRequest request;
        lock (gate)
        {
            if (disposed || pendingChangeCount == 0)
            {
                return;
            }

            request = new NetworkChangeRecoveryRequest(
                lastReason ?? "network_changed",
                pendingChangeCount,
                DateTimeOffset.Now);
            pendingChangeCount = 0;
            lastReason = null;
        }

        RecoveryRequested?.Invoke(this, request);
    }
}
