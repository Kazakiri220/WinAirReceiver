// SPDX-License-Identifier: GPL-3.0-or-later

namespace WinAirReceiver.Control;

public interface IDacpRemoteControlTransport : IDisposable
{
    Task<DacpRemoteControlHttpResult> SendAsync(
        DacpRemoteEndpoint endpoint,
        DacpRemoteControlSession session,
        DacpRemoteCommand command,
        CancellationToken cancellationToken);
}

public sealed record DacpRemoteControlHttpResult(bool Succeeded, int? StatusCode);
