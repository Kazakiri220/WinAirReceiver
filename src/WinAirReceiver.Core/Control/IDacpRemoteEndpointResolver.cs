// SPDX-License-Identifier: GPL-3.0-or-later

using System.Net;

namespace WinAirReceiver.Control;

public interface IDacpRemoteEndpointResolver
{
    Task<DacpRemoteEndpoint?> ResolveAsync(
        DacpRemoteControlSession session,
        IPAddress localAddress,
        CancellationToken cancellationToken);
}
