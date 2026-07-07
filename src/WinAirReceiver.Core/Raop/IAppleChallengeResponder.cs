// SPDX-License-Identifier: GPL-3.0-or-later

using System.Net;

namespace WinAirReceiver.Raop;

public interface IAppleChallengeResponder
{
    string? CreateResponse(string challengeBase64, IPAddress localAddress);
}
