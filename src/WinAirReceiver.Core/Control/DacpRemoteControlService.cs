// SPDX-License-Identifier: GPL-3.0-or-later

using System.Net;
using System.Net.Sockets;
using WinAirReceiver.Diagnostics;

namespace WinAirReceiver.Control;

public sealed class DacpRemoteControlService : IDacpRemoteControlSink, IDisposable
{
    private readonly object gate = new();
    private readonly IPAddress localAddress;
    private readonly IStructuredLogger logger;
    private readonly IDacpRemoteEndpointResolver endpointResolver;
    private readonly IDacpRemoteControlTransport transport;
    private DacpRemoteControlSession? currentSession;
    private DacpRemoteEndpoint? cachedEndpoint;
    private DacpRemoteControlStatus status = DacpRemoteControlStatus.Empty;
    private bool disposed;

    public DacpRemoteControlService(
        IPAddress localAddress,
        IStructuredLogger logger,
        IDacpRemoteEndpointResolver? endpointResolver = null,
        IDacpRemoteControlTransport? transport = null)
    {
        this.localAddress = localAddress;
        this.logger = logger;
        this.endpointResolver = endpointResolver ?? new MdnsDacpRemoteEndpointResolver();
        this.transport = transport ?? new DacpHttpRemoteControlTransport();
    }

    public event EventHandler? StatusChanged;

    public DacpRemoteControlStatus Status
    {
        get
        {
            lock (gate)
            {
                return status;
            }
        }
    }

    public void UpdateSession(DacpRemoteControlSession session)
    {
        ThrowIfDisposed();

        var changed = false;
        lock (gate)
        {
            if (currentSession is null || !currentSession.SameControlIdentity(session))
            {
                currentSession = session;
                cachedEndpoint = null;
                status = status with
                {
                    HasSession = true,
                    RemoteIp = session.RemoteIp,
                    SessionUpdatedAt = session.UpdatedAt,
                    DacpIdLength = session.DacpIdLength,
                    ActiveRemoteLength = session.ActiveRemoteLength,
                    LastError = null
                };
                changed = true;
            }
            else
            {
                currentSession = session;
                status = status with
                {
                    HasSession = true,
                    RemoteIp = session.RemoteIp,
                    SessionUpdatedAt = session.UpdatedAt
                };
            }
        }

        if (changed)
        {
            logger.Log("information", LogStages.Control, "dacp_remote_control_session_available", new Dictionary<string, object?>
            {
                ["remoteIp"] = session.RemoteIp,
                ["localAddress"] = session.LocalAddress?.ToString(),
                ["localAddressFamily"] = session.LocalAddress?.AddressFamily.ToString(),
                ["dacpIdLength"] = session.DacpIdLength,
                ["activeRemoteLength"] = session.ActiveRemoteLength
            }, remoteIp: session.RemoteIp);
            OnStatusChanged();
        }
    }

    public void ClearSession(DacpRemoteControlSession? session, string reason)
    {
        ThrowIfDisposed();

        var cleared = false;
        lock (gate)
        {
            if (currentSession is null)
            {
                return;
            }

            if (session is not null && !currentSession.SameControlIdentity(session))
            {
                return;
            }

            currentSession = null;
            cachedEndpoint = null;
            status = status with
            {
                HasSession = false,
                RemoteIp = null,
                SessionUpdatedAt = null,
                DacpIdLength = null,
                ActiveRemoteLength = null
            };
            cleared = true;
        }

        if (cleared)
        {
            logger.Log("information", LogStages.Control, "dacp_remote_control_session_cleared", new Dictionary<string, object?>
            {
                ["reason"] = reason
            }, remoteIp: session?.RemoteIp);
            OnStatusChanged();
        }
    }

    public async Task<DacpRemoteControlResult> SendCommandAsync(DacpRemoteCommand command, CancellationToken cancellationToken = default)
    {
        ThrowIfDisposed();

        DacpRemoteControlSession? session;
        DacpRemoteEndpoint? endpoint;
        var endpointFromCache = false;
        lock (gate)
        {
            session = currentSession;
            endpoint = cachedEndpoint;
            endpointFromCache = endpoint is not null;
        }

        if (session is null)
        {
            var result = DacpRemoteControlResult.Failed(command, "No active DACP remote control session.");
            UpdateCommandStatus(result);
            logger.Log("warning", LogStages.Control, "dacp_remote_control_command_unavailable", new Dictionary<string, object?>
            {
                ["command"] = command.ToString()
            });
            return result;
        }

        logger.Log("information", LogStages.Control, "dacp_remote_control_command_requested", new Dictionary<string, object?>
        {
            ["command"] = command.ToString(),
            ["remoteIp"] = session.RemoteIp,
            ["localAddress"] = GetResolverLocalAddress(session).ToString()
        }, remoteIp: session.RemoteIp);

        if (endpoint is null)
        {
            try
            {
                endpoint = await endpointResolver.ResolveAsync(session, GetResolverLocalAddress(session), cancellationToken).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is IOException or SocketException or InvalidOperationException or FormatException or ObjectDisposedException)
            {
                var result = DacpRemoteControlResult.Failed(command, ex.Message);
                UpdateCommandStatus(result);
                logger.Log("warning", LogStages.Control, "dacp_remote_control_endpoint_resolve_failed", new Dictionary<string, object?>
                {
                    ["command"] = command.ToString(),
                    ["message"] = ex.Message
                }, remoteIp: session.RemoteIp);
                return result;
            }
        }

        if (endpoint is null)
        {
            var result = DacpRemoteControlResult.Failed(command, "No matching _dacp._tcp endpoint was discovered.");
            UpdateCommandStatus(result);
            logger.Log("warning", LogStages.Control, "dacp_remote_control_endpoint_not_found", new Dictionary<string, object?>
            {
                ["command"] = command.ToString(),
                ["remoteIp"] = session.RemoteIp,
                ["dacpIdLength"] = session.DacpIdLength
            }, remoteIp: session.RemoteIp);
            return result;
        }

        if (!endpointFromCache)
        {
            CacheEndpoint(session, endpoint);
        }

        try
        {
            var httpResult = await transport.SendAsync(endpoint, session, command, cancellationToken).ConfigureAwait(false);
            if (!httpResult.Succeeded)
            {
                InvalidateCachedEndpoint(session, endpoint);
            }

            var result = new DacpRemoteControlResult(command, httpResult.Succeeded, endpoint, httpResult.StatusCode, httpResult.Succeeded ? null : "DACP endpoint returned a non-success status code.");
            UpdateCommandStatus(result);
            logger.Log(httpResult.Succeeded ? "information" : "warning", LogStages.Control, "dacp_remote_control_command_sent", new Dictionary<string, object?>
            {
                ["command"] = command.ToString(),
                ["endpoint"] = endpoint.EndpointText,
                ["endpointSource"] = endpointFromCache ? "cached" : "mdns",
                ["statusCode"] = httpResult.StatusCode,
                ["succeeded"] = httpResult.Succeeded
            }, remoteIp: session.RemoteIp);
            return result;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or IOException or SocketException or ObjectDisposedException)
        {
            InvalidateCachedEndpoint(session, endpoint);
            var result = DacpRemoteControlResult.Failed(command, ex.Message);
            UpdateCommandStatus(result with { Endpoint = endpoint });
            logger.Log("warning", LogStages.Control, "dacp_remote_control_command_failed", new Dictionary<string, object?>
            {
                ["command"] = command.ToString(),
                ["endpoint"] = endpoint.EndpointText,
                ["message"] = ex.Message
            }, remoteIp: session.RemoteIp);
            return result;
        }
    }

    public void Dispose()
    {
        if (disposed)
        {
            return;
        }

        disposed = true;
        transport.Dispose();
    }

    private void UpdateCommandStatus(DacpRemoteControlResult result)
    {
        lock (gate)
        {
            status = status with
            {
                LastCommand = result.Command.ToString(),
                LastCommandAt = DateTimeOffset.Now,
                LastCommandSucceeded = result.Succeeded,
                LastEndpoint = result.Endpoint?.EndpointText,
                LastStatusCode = result.StatusCode,
                LastError = result.Error
            };
        }

        OnStatusChanged();
    }

    private IPAddress GetResolverLocalAddress(DacpRemoteControlSession session)
    {
        return session.LocalAddress ?? localAddress;
    }

    private void CacheEndpoint(DacpRemoteControlSession session, DacpRemoteEndpoint endpoint)
    {
        lock (gate)
        {
            if (currentSession?.SameControlIdentity(session) == true)
            {
                cachedEndpoint = endpoint;
            }
        }
    }

    private void InvalidateCachedEndpoint(DacpRemoteControlSession session, DacpRemoteEndpoint endpoint)
    {
        lock (gate)
        {
            if (currentSession?.SameControlIdentity(session) == true && Equals(cachedEndpoint, endpoint))
            {
                cachedEndpoint = null;
            }
        }
    }

    private void ThrowIfDisposed()
    {
        ObjectDisposedException.ThrowIf(disposed, this);
    }

    private void OnStatusChanged()
    {
        StatusChanged?.Invoke(this, EventArgs.Empty);
    }
}
