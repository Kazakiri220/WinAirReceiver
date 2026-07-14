// SPDX-License-Identifier: GPL-3.0-or-later

namespace WinAirReceiver.Audio;

public sealed class PcmFrameGapFiller
{
    private readonly PcmAudioFormat format;
    private long? nextFramePosition;

    public PcmFrameGapFiller(PcmAudioFormat format)
    {
        this.format = format ?? throw new ArgumentNullException(nameof(format));
    }

    public IReadOnlyList<PcmAudioFrame> Fill(PcmAudioFrame frame)
    {
        ArgumentNullException.ThrowIfNull(frame);
        if (frame.Format != format)
        {
            throw new ArgumentException("PCM frame format does not match the filler format.", nameof(frame));
        }

        if (!nextFramePosition.HasValue)
        {
            nextFramePosition = checked(frame.FramePosition + frame.FrameCount);
            return [frame];
        }

        var expected = nextFramePosition.Value;
        var frameEnd = checked(frame.FramePosition + frame.FrameCount);
        if (frameEnd <= expected)
        {
            return Array.Empty<PcmAudioFrame>();
        }

        if (frame.FramePosition < expected)
        {
            var skippedFrames = checked((int)(expected - frame.FramePosition));
            var retainedFrames = frame.FrameCount - skippedFrames;
            var retainedBytes = frame.InterleavedBytes.AsSpan(checked(skippedFrames * format.BlockAlign)).ToArray();
            var trimmed = new PcmAudioFrame(format, retainedBytes, retainedFrames, expected, frame.IsSilence);
            nextFramePosition = checked(expected + retainedFrames);
            return [trimmed];
        }

        nextFramePosition = frameEnd;
        if (frame.FramePosition == expected)
        {
            return [frame];
        }

        var silentFrames = checked((int)(frame.FramePosition - expected));
        var silence = new PcmAudioFrame(
            format,
            new byte[checked(silentFrames * format.BlockAlign)],
            silentFrames,
            expected,
            isSilence: true);
        return [silence, frame];
    }
}
