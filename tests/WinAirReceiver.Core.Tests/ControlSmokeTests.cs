// SPDX-License-Identifier: GPL-3.0-or-later

using System.Net;
using WinAirReceiver.Control;

namespace WinAirReceiver.Core.Tests;

public static class ControlSmokeTests
{
    public static async Task<bool> SendsDacpRemoteControlCommandsAsync()
    {
        var logger = new TestStructuredLogger();
        var endpoint = new DacpRemoteEndpoint(IPAddress.Loopback, 3689, "ABCDEF0123456789._dacp._tcp.local.");
        var resolver = new FixedDacpRemoteEndpointResolver(endpoint);
        var transport = new RecordingDacpRemoteControlTransport();
        using var service = new DacpRemoteControlService(IPAddress.Loopback, logger, resolver, transport);
        service.UpdateSession(new DacpRemoteControlSession("ABCDEF0123456789", "123456789", "127.0.0.1", DateTimeOffset.Now));

        var playPause = await service.SendCommandAsync(DacpRemoteCommand.PlayPause).ConfigureAwait(false);
        var previous = await service.SendCommandAsync(DacpRemoteCommand.Previous).ConfigureAwait(false);
        var next = await service.SendCommandAsync(DacpRemoteCommand.Next).ConfigureAwait(false);

        return playPause.Succeeded
            && previous.Succeeded
            && next.Succeeded
            && transport.Commands.SequenceEqual(
                [DacpRemoteCommand.PlayPause, DacpRemoteCommand.Previous, DacpRemoteCommand.Next])
            && transport.ActiveRemoteValues.All(static value => value == "123456789")
            && service.Status.HasSession
            && service.Status.LastCommand == nameof(DacpRemoteCommand.Next)
            && service.Status.LastCommandSucceeded == true
            && logger.Events.Count(static e => e.Event == "dacp_remote_control_command_sent") == 3;
    }

    public static async Task<bool> UsesSessionLocalAddressForDacpEndpointResolutionAsync()
    {
        var fallbackLocalAddress = IPAddress.Parse("192.168.50.10");
        var sessionLocalAddress = IPAddress.Parse("10.0.0.10");
        var logger = new TestStructuredLogger();
        var endpoint = new DacpRemoteEndpoint(IPAddress.Loopback, 3689, "ABCDEF0123456789._dacp._tcp.local.");
        var resolver = new RecordingDacpRemoteEndpointResolver(endpoint);
        var transport = new RecordingDacpRemoteControlTransport();
        using var service = new DacpRemoteControlService(fallbackLocalAddress, logger, resolver, transport);
        service.UpdateSession(new DacpRemoteControlSession("ABCDEF0123456789", "123456789", "10.0.0.25", DateTimeOffset.Now, sessionLocalAddress));

        var result = await service.SendCommandAsync(DacpRemoteCommand.PlayPause).ConfigureAwait(false);

        return result.Succeeded
            && resolver.LocalAddresses.Count == 1
            && resolver.LocalAddresses[0].Equals(sessionLocalAddress)
            && logger.Events.Any(static e => e.Event == "dacp_remote_control_session_available"
                && Equals(e.Details.GetValueOrDefault("localAddress"), "10.0.0.10"));
    }

    public static async Task<bool> CachesDacpEndpointUntilSessionChangesAsync()
    {
        var logger = new TestStructuredLogger();
        var firstEndpoint = new DacpRemoteEndpoint(IPAddress.Parse("127.0.0.1"), 3689, "FIRST._dacp._tcp.local.");
        var secondEndpoint = new DacpRemoteEndpoint(IPAddress.Parse("127.0.0.2"), 3689, "SECOND._dacp._tcp.local.");
        var resolver = new SequenceDacpRemoteEndpointResolver(firstEndpoint, secondEndpoint);
        var transport = new RecordingDacpRemoteControlTransport();
        using var service = new DacpRemoteControlService(IPAddress.Loopback, logger, resolver, transport);
        var firstSession = new DacpRemoteControlSession("ABCDEF0123456789", "123456789", "127.0.0.1", DateTimeOffset.Now);
        service.UpdateSession(firstSession);

        var previous = await service.SendCommandAsync(DacpRemoteCommand.Previous).ConfigureAwait(false);
        var next = await service.SendCommandAsync(DacpRemoteCommand.Next).ConfigureAwait(false);

        service.UpdateSession(firstSession with
        {
            ActiveRemote = "987654321",
            UpdatedAt = DateTimeOffset.Now
        });
        var playPause = await service.SendCommandAsync(DacpRemoteCommand.PlayPause).ConfigureAwait(false);

        return previous.Succeeded
            && next.Succeeded
            && playPause.Succeeded
            && resolver.ResolveCalls == 2
            && transport.Endpoints.SequenceEqual([firstEndpoint, firstEndpoint, secondEndpoint])
            && transport.ActiveRemoteValues.SequenceEqual(["123456789", "123456789", "987654321"]);
    }

    private sealed class FixedDacpRemoteEndpointResolver(DacpRemoteEndpoint endpoint) : IDacpRemoteEndpointResolver
    {
        public Task<DacpRemoteEndpoint?> ResolveAsync(
            DacpRemoteControlSession session,
            IPAddress localAddress,
            CancellationToken cancellationToken)
        {
            return Task.FromResult<DacpRemoteEndpoint?>(endpoint);
        }
    }

    private sealed class RecordingDacpRemoteEndpointResolver(DacpRemoteEndpoint endpoint) : IDacpRemoteEndpointResolver
    {
        private readonly List<IPAddress> localAddresses = [];

        public IReadOnlyList<IPAddress> LocalAddresses => localAddresses;

        public Task<DacpRemoteEndpoint?> ResolveAsync(
            DacpRemoteControlSession session,
            IPAddress localAddress,
            CancellationToken cancellationToken)
        {
            localAddresses.Add(localAddress);
            return Task.FromResult<DacpRemoteEndpoint?>(endpoint);
        }
    }

    private sealed class SequenceDacpRemoteEndpointResolver(params DacpRemoteEndpoint[] endpoints) : IDacpRemoteEndpointResolver
    {
        private readonly Queue<DacpRemoteEndpoint> remaining = new(endpoints);

        public int ResolveCalls { get; private set; }

        public Task<DacpRemoteEndpoint?> ResolveAsync(
            DacpRemoteControlSession session,
            IPAddress localAddress,
            CancellationToken cancellationToken)
        {
            ResolveCalls++;
            return Task.FromResult<DacpRemoteEndpoint?>(remaining.Dequeue());
        }
    }

    private sealed class RecordingDacpRemoteControlTransport : IDacpRemoteControlTransport
    {
        private readonly List<DacpRemoteCommand> commands = [];
        private readonly List<DacpRemoteEndpoint> endpoints = [];
        private readonly List<string> activeRemoteValues = [];

        public IReadOnlyList<DacpRemoteCommand> Commands => commands;

        public IReadOnlyList<DacpRemoteEndpoint> Endpoints => endpoints;

        public IReadOnlyList<string> ActiveRemoteValues => activeRemoteValues;

        public Task<DacpRemoteControlHttpResult> SendAsync(
            DacpRemoteEndpoint endpoint,
            DacpRemoteControlSession session,
            DacpRemoteCommand command,
            CancellationToken cancellationToken)
        {
            commands.Add(command);
            endpoints.Add(endpoint);
            activeRemoteValues.Add(session.ActiveRemote);
            return Task.FromResult(new DacpRemoteControlHttpResult(Succeeded: true, StatusCode: 204));
        }

        public void Dispose()
        {
        }
    }
}
