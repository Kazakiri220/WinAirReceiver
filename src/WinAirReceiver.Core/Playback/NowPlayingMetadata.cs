// SPDX-License-Identifier: GPL-3.0-or-later

namespace WinAirReceiver.Playback;

public sealed record NowPlayingMetadata(
    string? Title,
    string? Artist,
    string? Album,
    string? Genre,
    string? Composer);
