// SPDX-License-Identifier: GPL-3.0-or-later

using System.Diagnostics;

namespace WinAirReceiver.Sender;

public interface IRaopSenderClock
{
    long TimestampFrequency { get; }

    long GetTimestamp();

    DateTimeOffset GetUtcNow();
}

public sealed class StopwatchRaopSenderClock : IRaopSenderClock
{
    public long TimestampFrequency => Stopwatch.Frequency;

    public long GetTimestamp() => Stopwatch.GetTimestamp();

    public DateTimeOffset GetUtcNow() => DateTimeOffset.UtcNow;
}

public sealed class RaopNtpClock
{
    private const long NtpEpochOffsetSeconds = 2_208_988_800;
    private readonly IRaopSenderClock clock;
    private readonly long startTimestamp;
    private readonly ulong startNtpTimestamp;

    public RaopNtpClock(IRaopSenderClock clock)
    {
        this.clock = clock ?? throw new ArgumentNullException(nameof(clock));
        if (clock.TimestampFrequency <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(clock), "Sender clock timestamp frequency must be positive.");
        }

        startTimestamp = clock.GetTimestamp();
        startNtpTimestamp = ToNtpTimestamp(clock.GetUtcNow());
    }

    public ulong GetTimestamp()
    {
        var elapsed = clock.GetTimestamp() - startTimestamp;
        if (elapsed < 0)
        {
            throw new InvalidOperationException("Sender monotonic clock moved backwards.");
        }

        var elapsedNtpFraction = checked((ulong)((elapsed * (double)(1UL << 32)) / clock.TimestampFrequency));
        return unchecked(startNtpTimestamp + elapsedNtpFraction);
    }

    public static ulong ToNtpTimestamp(DateTimeOffset value)
    {
        var utc = value.ToUniversalTime();
        var unixSeconds = utc.ToUnixTimeSeconds();
        var seconds = checked((ulong)(unixSeconds + NtpEpochOffsetSeconds));
        var remainingTicks = (utc - DateTimeOffset.FromUnixTimeSeconds(unixSeconds)).Ticks;
        var fraction = checked((ulong)((remainingTicks * (double)(1UL << 32)) / TimeSpan.TicksPerSecond));
        return (seconds << 32) | (fraction & uint.MaxValue);
    }
}
