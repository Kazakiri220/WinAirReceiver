// SPDX-License-Identifier: GPL-3.0-or-later

using WinAirReceiver;
using WinAirReceiver.Mdns;

namespace WinAirReceiver.Core.Tests;

public static class ArchitectureSmokeTests
{
    public static bool DefaultsAreDefined()
    {
        return ReceiverDefaults.ProductName == "WinAirReceiver"
            && ReceiverDefaults.DefaultRtspPort == 5000
            && ReceiverDefaults.DefaultHttpPort == 8080
            && ReceiverDefaults.MdnsPort == 5353
            && ReceiverDefaults.RaopServiceType == "_raop._tcp.local"
            && ReceiverDefaults.HttpServiceType == "_http._tcp.local";
    }

    public static bool UsesFocusedMdnsImplementationWithoutExternalDependency()
    {
        var referencedAssemblies = typeof(MdnsPublisher)
            .Assembly
            .GetReferencedAssemblies()
            .Select(static assembly => assembly.Name ?? string.Empty)
            .ToArray();

        var forbiddenNames = new[] { "Makaretu", "Zeroconf", "Bonjour" };
        return forbiddenNames.All(forbidden =>
            referencedAssemblies.All(name => !name.Contains(forbidden, StringComparison.OrdinalIgnoreCase)));
    }
}
