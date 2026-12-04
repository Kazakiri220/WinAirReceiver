// SPDX-License-Identifier: GPL-3.0-or-later

using System.Net;

namespace WinAirReceiver.Http;

public sealed class JoinCodeRateLimiter
{
    public const int DefaultMaxAttemptsPerAddress = 5;
    public const int DefaultMaxAttemptsGlobally = 50;
    public const int DefaultMaxTrackedAddressBuckets = 1024;

    private const string UnknownAddressBucket = "unknown";
    private readonly object gate = new();
    private readonly int maxAttemptsPerAddress;
    private readonly int maxAttemptsGlobally;
    private readonly int maxTrackedAddressBuckets;
    private readonly TimeSpan window;
    private readonly Dictionary<string, AttemptWindow> addressWindows = new(StringComparer.Ordinal);
    private DateTimeOffset? globalWindowStart;
    private int globalAttemptCount;

    public JoinCodeRateLimiter(
        int maxAttemptsPerAddress = DefaultMaxAttemptsPerAddress,
        int maxAttemptsGlobally = DefaultMaxAttemptsGlobally,
        int maxTrackedAddressBuckets = DefaultMaxTrackedAddressBuckets,
        TimeSpan? window = null)
    {
        if (maxAttemptsPerAddress <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(maxAttemptsPerAddress));
        }

        if (maxAttemptsGlobally <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(maxAttemptsGlobally));
        }

        if (maxTrackedAddressBuckets <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(maxTrackedAddressBuckets));
        }

        if (window is not null && window <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(window));
        }

        this.maxAttemptsPerAddress = maxAttemptsPerAddress;
        this.maxAttemptsGlobally = maxAttemptsGlobally;
        this.maxTrackedAddressBuckets = maxTrackedAddressBuckets;
        this.window = window ?? TimeSpan.FromMinutes(1);
    }

    public int TrackedAddressCount
    {
        get
        {
            lock (gate)
            {
                return addressWindows.Count;
            }
        }
    }

    public int GlobalAttemptCount
    {
        get
        {
            lock (gate)
            {
                return globalAttemptCount;
            }
        }
    }

    public bool TryConsume(string? remoteIp, DateTimeOffset now)
    {
        var addressKey = NormalizeAddress(remoteIp);
        lock (gate)
        {
            ResetGlobalWindowIfExpired(now);
            PruneExpiredAddressWindows(now);

            if (globalAttemptCount >= maxAttemptsGlobally)
            {
                return false;
            }

            globalAttemptCount++;

            if (!addressWindows.TryGetValue(addressKey, out var addressWindow))
            {
                if (addressWindows.Count >= maxTrackedAddressBuckets)
                {
                    return false;
                }

                addressWindow = new AttemptWindow(now, 0);
                addressWindows.Add(addressKey, addressWindow);
            }

            if (addressWindow.Count >= maxAttemptsPerAddress)
            {
                return false;
            }

            addressWindows[addressKey] = addressWindow with { Count = addressWindow.Count + 1 };
            return true;
        }
    }

    private void ResetGlobalWindowIfExpired(DateTimeOffset now)
    {
        if (globalWindowStart is null || IsExpired(globalWindowStart.Value, now))
        {
            globalWindowStart = now;
            globalAttemptCount = 0;
        }
    }

    private void PruneExpiredAddressWindows(DateTimeOffset now)
    {
        var expiredKeys = addressWindows
            .Where(pair => IsExpired(pair.Value.Start, now))
            .Select(static pair => pair.Key)
            .ToArray();
        foreach (var key in expiredKeys)
        {
            addressWindows.Remove(key);
        }
    }

    private bool IsExpired(DateTimeOffset start, DateTimeOffset now) =>
        now - start >= window;

    private static string NormalizeAddress(string? remoteIp)
    {
        if (string.IsNullOrWhiteSpace(remoteIp) || remoteIp.Length > 128)
        {
            return UnknownAddressBucket;
        }

        var candidate = remoteIp.Trim();
        return IPAddress.TryParse(candidate, out var address)
            ? address.ToString()
            : UnknownAddressBucket;
    }

    private readonly record struct AttemptWindow(DateTimeOffset Start, int Count);
}
