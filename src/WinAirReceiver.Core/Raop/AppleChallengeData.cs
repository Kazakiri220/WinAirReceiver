// SPDX-License-Identifier: GPL-3.0-or-later

using System.Net;

namespace WinAirReceiver.Raop;

internal static class AppleChallengeData
{
    public static byte[] Build(string challengeBase64, IPAddress localAddress, string deviceId)
    {
        var challenge = DecodeBase64NoPadding(challengeBase64);
        var ipBytes = localAddress.GetAddressBytes();
        var deviceBytes = ParseDeviceId(deviceId);
        var length = Math.Max(32, challenge.Length + ipBytes.Length + deviceBytes.Length);
        var data = new byte[length];

        var offset = 0;
        Buffer.BlockCopy(challenge, 0, data, offset, challenge.Length);
        offset += challenge.Length;
        Buffer.BlockCopy(ipBytes, 0, data, offset, ipBytes.Length);
        offset += ipBytes.Length;
        Buffer.BlockCopy(deviceBytes, 0, data, offset, deviceBytes.Length);

        return data;
    }

    private static byte[] DecodeBase64NoPadding(string value)
    {
        var normalized = value.Trim();
        var padding = normalized.Length % 4;
        if (padding > 0)
        {
            normalized = normalized.PadRight(normalized.Length + (4 - padding), '=');
        }

        return Convert.FromBase64String(normalized);
    }

    private static byte[] ParseDeviceId(string deviceId)
    {
        var hex = new string(deviceId.Where(Uri.IsHexDigit).ToArray());
        if (hex.Length < 12)
        {
            throw new ArgumentException("Device ID must contain at least 12 hexadecimal characters.", nameof(deviceId));
        }

        var bytes = new byte[6];
        for (var i = 0; i < bytes.Length; i++)
        {
            bytes[i] = Convert.ToByte(hex.Substring(i * 2, 2), 16);
        }

        return bytes;
    }
}