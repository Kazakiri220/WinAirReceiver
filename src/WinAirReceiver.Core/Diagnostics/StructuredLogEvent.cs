// SPDX-License-Identifier: GPL-3.0-or-later

namespace WinAirReceiver.Diagnostics;

public sealed record StructuredLogEvent(
    DateTimeOffset Timestamp,
    string Level,
    string Stage,
    string? SessionId,
    string? RemoteIp,
    string Event,
    IReadOnlyDictionary<string, object?> Details);