// SPDX-License-Identifier: GPL-3.0-or-later

namespace WinAirReceiver.Diagnostics;

public interface IStructuredLogger
{
    void Log(string level, string stage, string @event, IReadOnlyDictionary<string, object?>? details = null, string? sessionId = null, string? remoteIp = null);
}