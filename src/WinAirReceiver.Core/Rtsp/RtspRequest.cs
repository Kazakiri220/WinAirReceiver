// SPDX-License-Identifier: GPL-3.0-or-later

namespace WinAirReceiver.Rtsp;

public sealed record RtspRequest(
    string Method,
    string RequestUri,
    string Protocol,
    IReadOnlyDictionary<string, string> Headers,
    string Body)
{
    public string? GetHeader(string name)
    {
        return Headers.TryGetValue(name, out var value) ? value : null;
    }
}