// SPDX-License-Identifier: GPL-3.0-or-later

namespace WinAirReceiver.Sdp;

public static class SdpParser
{
    public static SdpSession Parse(string body)
    {
        var attributes = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var lines = body.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n');

        foreach (var rawLine in lines)
        {
            var line = rawLine.Trim();
            if (!line.StartsWith("a=", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var value = line[2..];
            var colon = value.IndexOf(':');
            if (colon < 0)
            {
                attributes[value] = string.Empty;
                continue;
            }

            attributes[value[..colon]] = value[(colon + 1)..];
        }

        return new SdpSession(attributes);
    }
}