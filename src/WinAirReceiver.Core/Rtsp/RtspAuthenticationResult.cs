// SPDX-License-Identifier: GPL-3.0-or-later

namespace WinAirReceiver.Rtsp;

public sealed record RtspAuthenticationResult(
    bool Succeeded,
    string? FailureReason,
    IReadOnlyDictionary<string, object?>? Diagnostics = null)
{
    public static RtspAuthenticationResult Success { get; } = new(true, null);

    public static RtspAuthenticationResult Failed(
        string reason,
        IReadOnlyDictionary<string, object?>? diagnostics = null) => new(false, reason, diagnostics);
}
