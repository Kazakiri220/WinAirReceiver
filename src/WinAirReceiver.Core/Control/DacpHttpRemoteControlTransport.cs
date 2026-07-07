// SPDX-License-Identifier: GPL-3.0-or-later

using System.Net;

namespace WinAirReceiver.Control;

public sealed class DacpHttpRemoteControlTransport : IDacpRemoteControlTransport
{
    private readonly HttpClient httpClient;
    private readonly bool ownsClient;

    public DacpHttpRemoteControlTransport()
        : this(new HttpClient { Timeout = TimeSpan.FromSeconds(2) }, ownsClient: true)
    {
    }

    internal DacpHttpRemoteControlTransport(HttpMessageHandler handler)
        : this(new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(2) }, ownsClient: true)
    {
    }

    internal DacpHttpRemoteControlTransport(HttpClient httpClient, bool ownsClient = false)
    {
        this.httpClient = httpClient;
        this.ownsClient = ownsClient;
    }

    public async Task<DacpRemoteControlHttpResult> SendAsync(
        DacpRemoteEndpoint endpoint,
        DacpRemoteControlSession session,
        DacpRemoteCommand command,
        CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, CreateCommandUri(endpoint, command));
        request.Headers.TryAddWithoutValidation("Active-Remote", session.ActiveRemote);
        request.Headers.TryAddWithoutValidation("Connection", "close");
        request.Headers.TryAddWithoutValidation("User-Agent", "WinAirReceiver/1.0");

        using var response = await httpClient.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken).ConfigureAwait(false);
        return new DacpRemoteControlHttpResult(
            response.StatusCode is >= HttpStatusCode.OK and < HttpStatusCode.MultipleChoices,
            (int)response.StatusCode);
    }

    public void Dispose()
    {
        if (ownsClient)
        {
            httpClient.Dispose();
        }
    }

    private static Uri CreateCommandUri(DacpRemoteEndpoint endpoint, DacpRemoteCommand command)
    {
        return new UriBuilder(Uri.UriSchemeHttp, endpoint.Address.ToString(), endpoint.Port, $"ctrl-int/1/{ToDacpPath(command)}").Uri;
    }

    private static string ToDacpPath(DacpRemoteCommand command)
    {
        return command switch
        {
            DacpRemoteCommand.PlayPause => "playpause",
            DacpRemoteCommand.Previous => "previtem",
            DacpRemoteCommand.Next => "nextitem",
            _ => throw new ArgumentOutOfRangeException(nameof(command), command, null)
        };
    }
}
