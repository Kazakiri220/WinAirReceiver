// SPDX-License-Identifier: GPL-3.0-or-later

using WinAirReceiver.Audio;
using WinAirReceiver.Diagnostics;
using WinAirReceiver.Windows.Audio;

namespace WinAirReceiver.Windows;

internal static class LoopbackCaptureSmokeCommand
{
    public static bool TryRun(string[] args, out int exitCode)
    {
        exitCode = 0;
        if (!args.Contains("--loopback-smoke", StringComparer.OrdinalIgnoreCase))
        {
            return false;
        }

        var durationSeconds = ReadPositiveIntOption(args, "--duration-seconds", fallback: 5, maximum: 30);
        var configDirectory = ReadOption(args, "--config-dir")
            ?? Path.Combine(Path.GetTempPath(), "WinAirReceiver", "loopback-smoke");
        try
        {
            Directory.CreateDirectory(configDirectory);
            using var logger = new WindowsStructuredLogger(configDirectory);
            var result = CaptureAsync(logger, TimeSpan.FromSeconds(durationSeconds)).GetAwaiter().GetResult();
            Console.WriteLine(result.Message);
            exitCode = result.Succeeded ? 0 : 2;
        }
        catch (Exception ex) when (ex is IOException
            or UnauthorizedAccessException
            or InvalidOperationException
            or ArgumentException
            or System.ComponentModel.Win32Exception
            or System.Runtime.InteropServices.COMException)
        {
            Console.Error.WriteLine($"Loopback capture smoke failed: {ex.Message}");
            exitCode = 2;
        }

        return true;
    }

    private static async Task<LoopbackSmokeResult> CaptureAsync(IStructuredLogger logger, TimeSpan duration)
    {
        await using var source = new WasapiLoopbackAudioSource(logger);
        using var cancellation = new CancellationTokenSource(duration);
        PcmAudioFormat? format = null;
        long? nextFramePosition = null;
        var capturedFrames = 0L;
        var silenceFrames = 0L;

        try
        {
            await foreach (var frame in source.ReadFramesAsync(cancellation.Token).ConfigureAwait(false))
            {
                format ??= frame.Format;
                if (frame.Format != format
                    || frame.InterleavedBytes.Length != checked(frame.FrameCount * format.BlockAlign)
                    || (nextFramePosition.HasValue && frame.FramePosition != nextFramePosition.Value))
                {
                    return LoopbackSmokeResult.Failed("Loopback capture returned inconsistent frame metadata.");
                }

                capturedFrames += frame.FrameCount;
                if (frame.IsSilence)
                {
                    silenceFrames += frame.FrameCount;
                }

                nextFramePosition = checked(frame.FramePosition + frame.FrameCount);
                if (capturedFrames >= format.SampleRate / 2)
                {
                    return LoopbackSmokeResult.SucceededResult(format, capturedFrames, silenceFrames);
                }
            }
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
        {
        }

        return LoopbackSmokeResult.Failed("No continuous half-second loopback capture was available before the timeout. Play local audio and retry.");
    }

    private static string? ReadOption(string[] args, string optionName)
    {
        for (var index = 0; index < args.Length; index++)
        {
            if (string.Equals(args[index], optionName, StringComparison.OrdinalIgnoreCase))
            {
                return index + 1 < args.Length ? args[index + 1] : null;
            }
        }

        return null;
    }

    private static int ReadPositiveIntOption(string[] args, string optionName, int fallback, int maximum)
    {
        var value = ReadOption(args, optionName);
        return int.TryParse(value, System.Globalization.CultureInfo.InvariantCulture, out var parsed)
            && parsed > 0
            && parsed <= maximum
            ? parsed
            : fallback;
    }

    private sealed record LoopbackSmokeResult(bool Succeeded, string Message)
    {
        public static LoopbackSmokeResult Failed(string message) => new(false, message);

        public static LoopbackSmokeResult SucceededResult(PcmAudioFormat format, long capturedFrames, long silenceFrames)
        {
            return new(
                true,
                string.Create(
                    System.Globalization.CultureInfo.InvariantCulture,
                    $"PASS: captured {capturedFrames} frames at {format.SampleRate} Hz, {format.Channels} channel(s), {format.SampleFormat}; silence frames {silenceFrames}."));
        }
    }
}
