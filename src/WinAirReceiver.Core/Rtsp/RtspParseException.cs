// SPDX-License-Identifier: GPL-3.0-or-later

namespace WinAirReceiver.Rtsp;

public sealed class RtspParseException : FormatException
{
    public RtspParseException(string message)
        : base(message)
    {
    }
}