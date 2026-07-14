// SPDX-License-Identifier: GPL-3.0-or-later

using WinAirReceiver.Diagnostics;

namespace WinAirReceiver.Http;

public interface ILocalWebStatusProvider
{
    LocalWebStatusSnapshot GetStatusSnapshot();

    LocalWebArtworkSnapshot? GetArtworkSnapshot();
}

public sealed record LocalWebStatusSnapshot(
    bool Running,
    bool Faulted,
    string? FaultCategory,
    string ReceiverName,
    bool SenderConnected,
    LocalWebNowPlayingSnapshot NowPlaying,
    LocalWebVolumeSnapshot Volume,
    LocalWebUploadSnapshot Upload,
    PipelineMetricsSnapshot? PipelineMetrics = null);

public sealed record LocalWebNowPlayingSnapshot(
    string? Title,
    string? Artist,
    string? Album,
    double? DurationSeconds,
    double? PositionSeconds,
    bool HasArtwork);

public sealed record LocalWebVolumeSnapshot(double? Decibels, bool? Muted);

public sealed record LocalWebUploadSnapshot(bool Enabled, long MaxBytes);

public sealed record LocalWebArtworkSnapshot(byte[] Bytes, string ContentType);
