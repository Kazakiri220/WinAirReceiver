// SPDX-License-Identifier: GPL-3.0-or-later

using System.Net;

namespace WinAirReceiver.Control;

public sealed record DacpRemoteEndpoint(IPAddress Address, int Port, string? ServiceName)
{
    public string AddressText => Address.ToString();

    public string EndpointText => string.Create(
        System.Globalization.CultureInfo.InvariantCulture,
        $"{Address}:{Port}");
}
