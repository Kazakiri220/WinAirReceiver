// SPDX-License-Identifier: GPL-3.0-or-later

using System.Buffers.Binary;
using System.Text;
using WinAirReceiver.Alac;
using WinAirReceiver.Audio;
using WinAirReceiver.Raop;

namespace WinAirReceiver.Core.Tests;

internal static class AudioControlAndRecordingSmokeTests
{
    public static bool ControllableSinkMultipliesAirPlayAndLocalVolume()
    {
        var fake = new RecordingFakeAudioSink();
        using var controllable = new ControllablePcmAudioSink(fake);

        if (!string.Equals(controllable.Name, fake.Name, StringComparison.Ordinal))
        {
            return false;
        }

        controllable.SetPlaybackVolume(0.5, muted: false);
        controllable.SetLocalVolume(0.5, muted: false);
        if (Math.Abs(fake.LastLinearGain - 0.25) > 0.0001 || fake.LastMuted)
        {
            return false;
        }

        controllable.SetLocalVolume(0.8, muted: true);
        if (Math.Abs(fake.LastLinearGain - 0.4) > 0.0001 || !fake.LastMuted)
        {
            return false;
        }

        controllable.SetLocalVolume(0.8, muted: false);
        controllable.SetPlaybackVolume(0.5, muted: true);
        if (!fake.LastMuted)
        {
            return false;
        }

        controllable.SetPlaybackVolume(1.0, muted: false);
        return Math.Abs(fake.LastLinearGain - 0.8) <= 0.0001 && !fake.LastMuted;
    }

    public static bool WavStreamRecorderWritesValidRiffWaveHeaderAndLosslessPcm()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), "WinAirReceiver-Tests", Guid.NewGuid().ToString("N"));
        try
        {
            var fake = new RecordingFakeAudioSink();
            using var recorder = new WavStreamRecorder();
            using var controllable = new ControllablePcmAudioSink(fake, recorder);

            // Empty session (no frames written) must not leave a dangling 0-byte file.
            var emptyStarted = recorder.Start(tempDir, new DateTimeOffset(2026, 12, 4, 22, 0, 0, TimeSpan.Zero));
            var emptyStopped = recorder.Stop();
            if (!emptyStarted.IsRecording
                || emptyStopped.IsRecording
                || emptyStopped.LastSavedFilePath is not null
                || Directory.EnumerateFiles(tempDir, "*.wav").Any())
            {
                return false;
            }

            // Mute playback locally while recording to verify WAV captures raw lossless unattenuated PCM.
            controllable.SetLocalVolume(0.0, muted: true);
            var format = new RaopAudioFormat(96, 352, 0, 16, 40, 10, 14, 2, 255, 0, 0, 44100);
            var sampleBytes = new byte[352 * 2 * 2];
            for (var i = 0; i < 352 * 2; i++)
            {
                BinaryPrimitives.WriteInt16LittleEndian(sampleBytes.AsSpan(i * 2, 2), unchecked((short)(i - 1000)));
            }

            var pcm = new AlacPcmBuffer(sampleBytes, 16, 2, 352, 2, IsInterleaved: true, IsLittleEndian: true, []);

            _ = recorder.Start(tempDir, new DateTimeOffset(2026, 12, 4, 22, 1, 0, TimeSpan.Zero));
            var writeResult = controllable.Write(pcm, format);
            controllable.Reset(); // Pause/FLUSH should not abort an active recording.
            _ = controllable.Write(pcm, format);
            var stopped = recorder.Stop();

            if (!writeResult.Accepted
                || stopped.IsRecording
                || string.IsNullOrWhiteSpace(stopped.LastSavedFilePath)
                || !File.Exists(stopped.LastSavedFilePath))
            {
                return false;
            }

            var wavBytes = File.ReadAllBytes(stopped.LastSavedFilePath);
            var expectedDataLen = sampleBytes.Length * 2;
            if (wavBytes.Length != 44 + expectedDataLen)
            {
                return false;
            }

            var riff = Encoding.ASCII.GetString(wavBytes, 0, 4);
            var riffSize = BinaryPrimitives.ReadUInt32LittleEndian(wavBytes.AsSpan(4, 4));
            var wave = Encoding.ASCII.GetString(wavBytes, 8, 4);
            var fmt = Encoding.ASCII.GetString(wavBytes, 12, 4);
            var fmtSize = BinaryPrimitives.ReadUInt32LittleEndian(wavBytes.AsSpan(16, 4));
            var audioFormat = BinaryPrimitives.ReadUInt16LittleEndian(wavBytes.AsSpan(20, 2));
            var channels = BinaryPrimitives.ReadUInt16LittleEndian(wavBytes.AsSpan(22, 2));
            var sampleRate = BinaryPrimitives.ReadUInt32LittleEndian(wavBytes.AsSpan(24, 4));
            var bitsPerSample = BinaryPrimitives.ReadUInt16LittleEndian(wavBytes.AsSpan(34, 2));
            var dataTag = Encoding.ASCII.GetString(wavBytes, 36, 4);
            var dataSize = BinaryPrimitives.ReadUInt32LittleEndian(wavBytes.AsSpan(40, 4));

            return riff == "RIFF"
                && riffSize == (uint)(36 + expectedDataLen)
                && wave == "WAVE"
                && fmt == "fmt "
                && fmtSize == 16
                && audioFormat == 1
                && channels == 2
                && sampleRate == 44100
                && bitsPerSample == 16
                && dataTag == "data"
                && dataSize == (uint)expectedDataLen
                && wavBytes.AsSpan(44, sampleBytes.Length).SequenceEqual(sampleBytes)
                && wavBytes.AsSpan(44 + sampleBytes.Length, sampleBytes.Length).SequenceEqual(sampleBytes);
        }
        finally
        {
            try
            {
                if (Directory.Exists(tempDir))
                {
                    Directory.Delete(tempDir, recursive: true);
                }
            }
            catch (Exception)
            {
            }
        }
    }

    private sealed class RecordingFakeAudioSink : IPcmAudioSink
    {
        public string Name => "fake-pcm-sink";
        public double LastLinearGain { get; private set; } = 1.0;
        public bool LastMuted { get; private set; }

        public PcmAudioSinkWriteResult Write(AlacPcmBuffer pcm, RaopAudioFormat format) =>
            new(true, pcm.SampleCount, pcm.InterleavedLittleEndianBytes.Length, 0, 0, null, null, null);

        public void SetPlaybackVolume(double linearGain, bool muted)
        {
            LastLinearGain = linearGain;
            LastMuted = muted;
        }

        public void Reset()
        {
        }

        public void Dispose()
        {
        }
    }
}
