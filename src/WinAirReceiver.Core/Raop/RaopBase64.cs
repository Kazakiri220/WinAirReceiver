// SPDX-License-Identifier: GPL-3.0-or-later

namespace WinAirReceiver.Raop;

internal static class RaopBase64
{
    public static byte[] Decode(string value)
    {
        var compact = new string(value.Where(static c => !char.IsWhiteSpace(c)).ToArray());
        var remainder = compact.Length % 4;
        compact = remainder switch
        {
            0 => compact,
            2 => compact + "==",
            3 => compact + "=",
            _ => throw new FormatException("Invalid Base64 length.")
        };

        return Convert.FromBase64String(compact);
    }
}
