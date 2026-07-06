// SPDX-License-Identifier: GPL-3.0-or-later

using WinAirReceiver.Alac;
using WinAirReceiver.Raop;

namespace WinAirReceiver.Audio;

public interface IPcmAudioSink : IDisposable
{
    string Name { get; }

    PcmAudioSinkWriteResult Write(AlacPcmBuffer pcm, RaopAudioFormat format);

    void SetPlaybackVolume(double linearGain, bool muted);

    void Reset();
}

public sealed record PcmAudioSinkWriteResult(
    bool Accepted,
    int FramesSubmitted,
    int BytesSubmitted,
    int FramesDropped,
    int BytesDropped,
    int? AvailableFrames,
    int? PaddingFrames,
    string? Error);
