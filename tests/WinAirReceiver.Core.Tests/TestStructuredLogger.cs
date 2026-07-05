// SPDX-License-Identifier: GPL-3.0-or-later

using WinAirReceiver.Diagnostics;

namespace WinAirReceiver.Core.Tests;

internal sealed class TestStructuredLogger : IStructuredLogger
{
    private readonly object gate = new();
    private readonly List<StructuredLogEvent> events = [];

    public IReadOnlyList<StructuredLogEvent> Events
    {
        get
        {
            lock (gate)
            {
                return events.ToArray();
            }
        }
    }

    public void Log(string level, string stage, string @event, IReadOnlyDictionary<string, object?>? details = null, string? sessionId = null, string? remoteIp = null)
    {
        var logEvent = new StructuredLogEvent(
            DateTimeOffset.UtcNow,
            level,
            stage,
            sessionId,
            remoteIp,
            @event,
            details ?? new Dictionary<string, object?>());

        lock (gate)
        {
            events.Add(logEvent);
        }
    }
}
