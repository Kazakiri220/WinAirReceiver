// SPDX-License-Identifier: GPL-3.0-or-later

using System.Net;

namespace WinAirReceiver.Network;

public sealed record NetworkInterfaceSelection(
    IReadOnlyList<NetworkInterfaceCandidate> Candidates,
    NetworkInterfaceCandidate PrimaryCandidate,
    IReadOnlyList<NetworkInterfaceCandidate> AdvertisedCandidates,
    IPAddress RtspListenAddress,
    bool IsAutomatic)
{
    public bool IsMultiInterface => AdvertisedCandidates.Count > 1;
}
