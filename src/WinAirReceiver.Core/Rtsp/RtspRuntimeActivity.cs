// SPDX-License-Identifier: GPL-3.0-or-later

namespace WinAirReceiver.Rtsp;

public sealed record RtspRuntimeActivity(
    string Kind,
    DateTimeOffset Timestamp);
