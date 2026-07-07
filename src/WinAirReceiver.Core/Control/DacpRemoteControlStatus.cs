// SPDX-License-Identifier: GPL-3.0-or-later

namespace WinAirReceiver.Control;

public sealed record DacpRemoteControlStatus(
    bool HasSession,
    string? RemoteIp,
    DateTimeOffset? SessionUpdatedAt,
    int? DacpIdLength,
    int? ActiveRemoteLength,
    string? LastCommand,
    DateTimeOffset? LastCommandAt,
    bool? LastCommandSucceeded,
    string? LastEndpoint,
    int? LastStatusCode,
    string? LastError)
{
    public static DacpRemoteControlStatus Empty { get; } = new(
        HasSession: false,
        RemoteIp: null,
        SessionUpdatedAt: null,
        DacpIdLength: null,
        ActiveRemoteLength: null,
        LastCommand: null,
        LastCommandAt: null,
        LastCommandSucceeded: null,
        LastEndpoint: null,
        LastStatusCode: null,
        LastError: null);
}
