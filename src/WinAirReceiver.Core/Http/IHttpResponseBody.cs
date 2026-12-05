// SPDX-License-Identifier: GPL-3.0-or-later

namespace WinAirReceiver.Http;

internal interface IHttpResponseBody : IAsyncDisposable
{
    long? Length { get; }

    ValueTask WriteToAsync(Stream destination, CancellationToken cancellationToken);
}
