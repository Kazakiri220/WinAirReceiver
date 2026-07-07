// SPDX-License-Identifier: GPL-3.0-or-later

namespace WinAirReceiver.Rtsp;

public interface IRtspRequestAuthenticator
{
    bool IsEnabled { get; }

    RtspAuthenticationResult Authenticate(RtspRequest request);

    string CreateChallengeHeader();
}
