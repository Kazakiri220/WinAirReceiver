// SPDX-License-Identifier: GPL-3.0-or-later

namespace WinAirReceiver.Sdp;

public sealed record SdpSession(IReadOnlyDictionary<string, string> Attributes)
{
    public string? GetAttribute(string name)
    {
        return Attributes.TryGetValue(name, out var value) ? value : null;
    }
}