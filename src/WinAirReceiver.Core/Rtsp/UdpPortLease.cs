// SPDX-License-Identifier: GPL-3.0-or-later

using System.Net;
using System.Net.Sockets;

namespace WinAirReceiver.Rtsp;

internal sealed class UdpPortLease : IDisposable
{
    private readonly UdpClient client;

    public UdpPortLease(IPAddress address)
    {
        client = new UdpClient(new IPEndPoint(address, 0));
        Port = ((IPEndPoint)client.Client.LocalEndPoint!).Port;
    }

    public int Port { get; }

    internal UdpClient Client => client;

    public void Dispose()
    {
        client.Dispose();
    }
}
