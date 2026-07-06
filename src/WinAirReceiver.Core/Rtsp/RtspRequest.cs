// SPDX-License-Identifier: GPL-3.0-or-later

using System.Text;

namespace WinAirReceiver.Rtsp;

public sealed record RtspRequest(
    string Method,
    string RequestUri,
    string Protocol,
    IReadOnlyDictionary<string, string> Headers,
    byte[] BodyBytes)
{
    public string Body => Encoding.UTF8.GetString(BodyBytes);

    public string? GetHeader(string name)
    {
        return Headers.TryGetValue(name, out var value) ? value : null;
    }
}
