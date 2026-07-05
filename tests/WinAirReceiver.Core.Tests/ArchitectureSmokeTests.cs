// SPDX-License-Identifier: GPL-3.0-or-later

using WinAirReceiver;

namespace WinAirReceiver.Core.Tests;

public static class ArchitectureSmokeTests
{
    public static bool DefaultsAreDefined()
    {
        return ReceiverDefaults.ProductName == "WinAirReceiver"
            && ReceiverDefaults.DefaultRtspPort == 5000
            && ReceiverDefaults.MdnsPort == 5353
            && ReceiverDefaults.RaopServiceType == "_raop._tcp.local";
    }
}