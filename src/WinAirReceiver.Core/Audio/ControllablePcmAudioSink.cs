// SPDX-License-Identifier: GPL-3.0-or-later

using WinAirReceiver.Alac;
using WinAirReceiver.Raop;

namespace WinAirReceiver.Audio;

public sealed class ControllablePcmAudioSink : IPcmAudioSink
{
    private readonly object gate = new();
    private readonly IPcmAudioSink inner;
    private readonly WavStreamRecorder? recorder;
    private double airPlayLinearGain = 1.0;
    private bool airPlayMuted;
    private double localLinearGain = 1.0;
    private bool localMuted;
    private bool disposed;

    public ControllablePcmAudioSink(IPcmAudioSink inner, WavStreamRecorder? recorder = null)
    {
        ArgumentNullException.ThrowIfNull(inner);
        this.inner = inner;
        this.recorder = recorder;
    }

    public string Name => inner.Name;

    public PcmAudioSinkWriteResult Write(AlacPcmBuffer pcm, RaopAudioFormat format)
    {
        // Tap unattenuated 16-bit lossless PCM before delegating playback attenuation.
        recorder?.WriteFrame(pcm, format);
        return inner.Write(pcm, format);
    }

    public void SetPlaybackVolume(double linearGain, bool muted)
    {
        lock (gate)
        {
            if (disposed)
            {
                return;
            }

            airPlayLinearGain = double.IsFinite(linearGain) ? Math.Clamp(linearGain, 0.0, 1.0) : 1.0;
            airPlayMuted = muted;
            ApplyEffectiveVolumeUnderLock();
        }
    }

    public void SetLocalVolume(double linearGain, bool muted)
    {
        lock (gate)
        {
            if (disposed)
            {
                return;
            }

            localLinearGain = double.IsFinite(linearGain) ? Math.Clamp(linearGain, 0.0, 1.0) : 1.0;
            localMuted = muted;
            ApplyEffectiveVolumeUnderLock();
        }
    }

    public void Reset()
    {
        // AirPlay FLUSH on pause/seek calls Reset(); keep active WAV recording continuous until user stops it.
        inner.Reset();
    }

    public void Dispose()
    {
        lock (gate)
        {
            if (disposed)
            {
                return;
            }

            disposed = true;
        }

        recorder?.Stop();
        inner.Dispose();
    }

    private void ApplyEffectiveVolumeUnderLock()
    {
        inner.SetPlaybackVolume(airPlayLinearGain * localLinearGain, airPlayMuted || localMuted);
    }
}
