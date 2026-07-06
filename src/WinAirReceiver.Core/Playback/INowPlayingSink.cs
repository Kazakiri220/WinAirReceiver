// SPDX-License-Identifier: GPL-3.0-or-later

namespace WinAirReceiver.Playback;

public interface INowPlayingSink
{
    void UpdateMetadata(NowPlayingMetadata metadata);

    void UpdateArtwork(string mimeType, byte[] bytes);

    void UpdateProgress(NowPlayingProgress progress);

    void UpdateVolume(NowPlayingVolume volume);

    void Reset();
}
