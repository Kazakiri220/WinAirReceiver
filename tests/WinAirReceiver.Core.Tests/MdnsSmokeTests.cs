// SPDX-License-Identifier: GPL-3.0-or-later

using System.Net;
using WinAirReceiver.Mdns;

namespace WinAirReceiver.Core.Tests;

public static class MdnsSmokeTests
{
    public static bool ResponseContainsRaopRecords()
    {
        var profile = MdnsServiceProfile.Create(
            "AABBCCDDEEFF",
            "Windows AirPlay",
            IPAddress.Parse("192.168.50.194"),
            5000);
        var publisher = new MdnsPublisher(profile, new TestStructuredLogger());
        var response = publisher.BuildResponseForTest();
        var answers = DnsPacketReader.ReadAnswers(response);

        return answers.Count == 4
            && answers.Any(static a => a.Type == 12)
            && answers.Any(static a => a.Type == 33)
            && answers.Any(static a => a.Type == 16)
            && answers.Any(static a => a.Type == 1)
            && answers.Any(a => string.Equals(a.Name, ReceiverDefaults.RaopServiceType + ".", StringComparison.OrdinalIgnoreCase))
            && answers.Any(a => string.Equals(a.Name, "aabbccddeeff@windows airplay._raop._tcp.local.", StringComparison.OrdinalIgnoreCase));
    }
}