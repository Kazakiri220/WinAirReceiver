// SPDX-License-Identifier: GPL-3.0-or-later

namespace WinAirReceiver.Diagnostics;

public enum ReceiverStage
{
    Startup,
    Discovery,
    Rtsp,
    Rtp,
    Crypto,
    Alac,
    Audio,
    Session,
    Environment
}