// SPDX-License-Identifier: GPL-3.0-or-later

using System.Net;
using System.Net.Sockets;
using WinAirReceiver.Http;

namespace WinAirReceiver.Windows.FileExchange;

internal static class FileExchangeUrlBuilder
{
    public static bool TryBuild(
        IPAddress? address,
        int port,
        string? token,
        out string baseUrl,
        out string directUrl)
    {
        baseUrl = string.Empty;
        directUrl = string.Empty;
        if (!IsReachablePrivateIpv4(address)
            || port is <= 0 or > 65535
            || !FileExchangeSecrets.IsValidDirectToken(token))
        {
            return false;
        }

        var authority = string.Create(
            System.Globalization.CultureInfo.InvariantCulture,
            $"http://{address}:{port}");
        baseUrl = authority + "/";
        directUrl = string.Concat(baseUrl, "x/", token, "/");
        return true;
    }

    public static bool IsReachablePrivateIpv4(IPAddress? address)
    {
        if (address is null || address.AddressFamily != AddressFamily.InterNetwork || IPAddress.IsLoopback(address))
        {
            return false;
        }

        var bytes = address.GetAddressBytes();
        return bytes.Length == 4
            && (bytes[0] == 10
                || (bytes[0] == 172 && bytes[1] >= 16 && bytes[1] <= 31)
                || (bytes[0] == 192 && bytes[1] == 168)
                || (bytes[0] == 169 && bytes[1] == 254));
    }
}
