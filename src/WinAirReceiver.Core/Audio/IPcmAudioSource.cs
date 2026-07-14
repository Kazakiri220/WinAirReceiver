// SPDX-License-Identifier: GPL-3.0-or-later

namespace WinAirReceiver.Audio;

public interface IPcmAudioSource : IAsyncDisposable
{
    string Name { get; }

    PcmAudioFormat? CurrentFormat { get; }

    IAsyncEnumerable<PcmAudioFrame> ReadFramesAsync(CancellationToken cancellationToken);
}

public enum PcmSampleFormat
{
    SignedInt16,
    IeeeFloat32
}

public sealed record PcmAudioFormat
{
    public PcmAudioFormat(int sampleRate, int channels, PcmSampleFormat sampleFormat)
    {
        if (sampleRate is < 8_000 or > 384_000)
        {
            throw new ArgumentOutOfRangeException(nameof(sampleRate), "PCM sample rate must be between 8 kHz and 384 kHz.");
        }

        if (channels is < 1 or > 32)
        {
            throw new ArgumentOutOfRangeException(nameof(channels), "PCM channel count must be between 1 and 32.");
        }

        SampleRate = sampleRate;
        Channels = channels;
        SampleFormat = sampleFormat;
    }

    public int SampleRate { get; }

    public int Channels { get; }

    public PcmSampleFormat SampleFormat { get; }

    public int BytesPerSample => SampleFormat switch
    {
        PcmSampleFormat.SignedInt16 => sizeof(short),
        PcmSampleFormat.IeeeFloat32 => sizeof(float),
        _ => throw new InvalidOperationException("Unsupported PCM sample format.")
    };

    public int BlockAlign => checked(Channels * BytesPerSample);
}

public sealed record PcmAudioFrame
{
    public PcmAudioFrame(
        PcmAudioFormat format,
        byte[] interleavedBytes,
        int frameCount,
        long framePosition,
        bool isSilence)
    {
        ArgumentNullException.ThrowIfNull(format);
        ArgumentNullException.ThrowIfNull(interleavedBytes);
        if (frameCount <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(frameCount), "PCM frames must contain at least one frame.");
        }

        if (framePosition < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(framePosition), "PCM frame positions cannot be negative.");
        }

        var requiredBytes = checked(frameCount * format.BlockAlign);
        if (interleavedBytes.Length != requiredBytes)
        {
            throw new ArgumentException("PCM byte length must exactly match the frame count and format.", nameof(interleavedBytes));
        }

        Format = format;
        InterleavedBytes = interleavedBytes;
        FrameCount = frameCount;
        FramePosition = framePosition;
        IsSilence = isSilence;
    }

    public PcmAudioFormat Format { get; }

    public byte[] InterleavedBytes { get; }

    public int FrameCount { get; }

    public long FramePosition { get; }

    public bool IsSilence { get; }
}
