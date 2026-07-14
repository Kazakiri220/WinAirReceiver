// SPDX-License-Identifier: GPL-3.0-or-later

namespace WinAirReceiver;

public static class ReceiverDefaults
{
    public const string ProductName = "WinAirReceiver";
    public const string DefaultReceiverName = "Windows AirPlay";
    public const int DefaultRtspPort = 5000;
    public const int DefaultHttpPort = 8080;
    public const int MdnsPort = 5353;
    public const string MdnsMulticastAddress = "224.0.0.251";
    public const string MdnsIpv6MulticastAddress = "ff02::fb";
    public const string RaopServiceType = "_raop._tcp.local";
    public const string HttpServiceType = "_http._tcp.local";
}
