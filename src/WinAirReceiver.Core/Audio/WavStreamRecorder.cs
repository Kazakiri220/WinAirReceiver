// SPDX-License-Identifier: GPL-3.0-or-later

using System.Buffers.Binary;
using System.Globalization;
using WinAirReceiver.Alac;
using WinAirReceiver.Raop;

namespace WinAirReceiver.Audio;

public sealed record WavRecordingStatus(
    bool IsRecording,
    string? ActiveFilePath,
    string? LastSavedFilePath,
    long DataBytesWritten,
    TimeSpan Duration,
    string? LastError);

public sealed class WavStreamRecorder : IDisposable
{
    private const int WaveHeaderBytes = 44;
    private const int HeaderPatchIntervalFrames = 220_500;
    private const long MaxWavDataBytes = uint.MaxValue - 36L;

    private readonly object gate = new();
    private int recordingActive;
    private FileStream? activeStream;
    private string? activeOutputDirectory;
    private string? activeFilePath;
    private string? lastSavedFilePath;
    private string? lastError;
    private bool headerWritten;
    private int recordedSampleRate;
    private int recordedChannels;
    private long dataBytesWritten;
    private long framesWritten;
    private long framesSinceLastHeaderPatch;
    private DateTimeOffset? sessionStartTimestamp;
    private bool disposed;

    public event EventHandler? StatusChanged;

    public WavRecordingStatus GetStatus()
    {
        lock (gate)
        {
            return GetStatusUnderLock();
        }
    }

    public WavRecordingStatus Start(string outputDirectory, DateTimeOffset? now = null)
    {
        if (string.IsNullOrWhiteSpace(outputDirectory))
        {
            throw new ArgumentException("Output directory cannot be empty.", nameof(outputDirectory));
        }

        var fullDirectory = Path.GetFullPath(outputDirectory);
        Directory.CreateDirectory(fullDirectory);

        WavRecordingStatus snapshot;
        lock (gate)
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            if (activeStream is not null || Volatile.Read(ref recordingActive) == 1)
            {
                _ = StopUnderLock();
            }

            var timestamp = now ?? DateTimeOffset.Now;
            var stream = OpenUniqueWaveFileStream(fullDirectory, timestamp, out var filePath);
            activeOutputDirectory = fullDirectory;
            activeFilePath = filePath;
            activeStream = stream;
            sessionStartTimestamp = timestamp;
            headerWritten = false;
            recordedSampleRate = 0;
            recordedChannels = 0;
            dataBytesWritten = 0;
            framesWritten = 0;
            framesSinceLastHeaderPatch = 0;
            lastError = null;
            Volatile.Write(ref recordingActive, 1);
            snapshot = GetStatusUnderLock();
        }

        StatusChanged?.Invoke(this, EventArgs.Empty);
        return snapshot;
    }

    public void WriteFrame(AlacPcmBuffer pcm, RaopAudioFormat format)
    {
        if (Volatile.Read(ref recordingActive) == 0)
        {
            return;
        }

        ArgumentNullException.ThrowIfNull(pcm);
        ArgumentNullException.ThrowIfNull(format);

        if (!pcm.IsInterleaved
            || !pcm.IsLittleEndian
            || pcm.BitsPerSample != 16
            || pcm.BytesPerSample != 2
            || format.SampleSize != 16
            || format.Channels is not (1 or 2)
            || format.SampleRate <= 0
            || pcm.ChannelCount != format.Channels
            || pcm.SampleCount <= 0)
        {
            return;
        }

        var byteCount = checked(pcm.SampleCount * pcm.ChannelCount * pcm.BytesPerSample);
        if (byteCount <= 0 || pcm.InterleavedLittleEndianBytes.Length < byteCount)
        {
            return;
        }

        var notify = false;
        lock (gate)
        {
            if (disposed || Volatile.Read(ref recordingActive) == 0 || activeStream is null)
            {
                return;
            }

            try
            {
                if (headerWritten
                    && (format.SampleRate != recordedSampleRate
                        || format.Channels != recordedChannels
                        || dataBytesWritten > MaxWavDataBytes - byteCount))
                {
                    FinalizeActiveFileUnderLock();
                    var nextTimestamp = DateTimeOffset.Now;
                    if (sessionStartTimestamp is { } prev && nextTimestamp <= prev)
                    {
                        nextTimestamp = prev.AddSeconds(1);
                    }

                    sessionStartTimestamp = nextTimestamp;
                    activeStream = OpenUniqueWaveFileStream(
                        activeOutputDirectory!,
                        nextTimestamp,
                        out var nextPath);
                    activeFilePath = nextPath;
                    headerWritten = false;
                    recordedSampleRate = 0;
                    recordedChannels = 0;
                    dataBytesWritten = 0;
                    framesWritten = 0;
                    framesSinceLastHeaderPatch = 0;
                    notify = true;
                }

                if (!headerWritten)
                {
                    recordedSampleRate = format.SampleRate;
                    recordedChannels = format.Channels;
                    WriteWaveHeader(activeStream, recordedSampleRate, recordedChannels, 0);
                    headerWritten = true;
                    notify = true;
                }

                activeStream.Write(pcm.InterleavedLittleEndianBytes.AsSpan(0, byteCount));
                dataBytesWritten += byteCount;
                framesWritten += pcm.SampleCount;
                framesSinceLastHeaderPatch += pcm.SampleCount;

                if (framesSinceLastHeaderPatch >= HeaderPatchIntervalFrames && activeStream.CanSeek)
                {
                    PatchWaveHeader(activeStream, recordedSampleRate, recordedChannels, dataBytesWritten);
                    framesSinceLastHeaderPatch = 0;
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ObjectDisposedException or NotSupportedException)
            {
                lastError = ex.Message;
                SafeCloseOnFailureUnderLock();
                notify = true;
            }
        }

        if (notify)
        {
            StatusChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    public WavRecordingStatus Stop()
    {
        WavRecordingStatus snapshot;
        bool changed;
        lock (gate)
        {
            changed = Volatile.Read(ref recordingActive) != 0 || activeStream is not null;
            snapshot = changed ? StopUnderLock() : GetStatusUnderLock();
        }

        if (changed)
        {
            StatusChanged?.Invoke(this, EventArgs.Empty);
        }

        return snapshot;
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
            _ = StopUnderLock();
        }
    }

    private WavRecordingStatus StopUnderLock()
    {
        Volatile.Write(ref recordingActive, 0);
        if (activeStream is not null)
        {
            try
            {
                FinalizeActiveFileUnderLock();
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ObjectDisposedException or NotSupportedException)
            {
                lastError = ex.Message;
                SafeCloseOnFailureUnderLock();
            }
        }

        activeStream = null;
        activeFilePath = null;
        activeOutputDirectory = null;
        headerWritten = false;
        recordedSampleRate = 0;
        recordedChannels = 0;
        dataBytesWritten = 0;
        framesWritten = 0;
        framesSinceLastHeaderPatch = 0;
        return GetStatusUnderLock();
    }

    private void FinalizeActiveFileUnderLock()
    {
        if (activeStream is null)
        {
            return;
        }

        var path = activeFilePath;
        var hasAudio = headerWritten && dataBytesWritten > 0 && recordedSampleRate > 0 && recordedChannels > 0;
        try
        {
            if (hasAudio && activeStream.CanSeek)
            {
                PatchWaveHeader(activeStream, recordedSampleRate, recordedChannels, dataBytesWritten);
            }

            activeStream.Flush();
        }
        finally
        {
            activeStream.Dispose();
            activeStream = null;
        }

        if (hasAudio)
        {
            lastSavedFilePath = path;
        }
        else if (!string.IsNullOrWhiteSpace(path))
        {
            TryDeleteEmptyFile(path);
        }
    }

    private void SafeCloseOnFailureUnderLock()
    {
        Volatile.Write(ref recordingActive, 0);
        var path = activeFilePath;
        var hasAudio = headerWritten && dataBytesWritten > 0 && recordedSampleRate > 0 && recordedChannels > 0;
        try
        {
            if (hasAudio && activeStream is { CanSeek: true, CanWrite: true })
            {
                PatchWaveHeader(activeStream, recordedSampleRate, recordedChannels, dataBytesWritten);
                activeStream.Flush();
                lastSavedFilePath = path;
            }
        }
        catch (Exception)
        {
        }
        finally
        {
            activeStream?.Dispose();
            activeStream = null;
            if (!hasAudio && !string.IsNullOrWhiteSpace(path))
            {
                TryDeleteEmptyFile(path);
            }
        }
    }

    private WavRecordingStatus GetStatusUnderLock()
    {
        var duration = recordedSampleRate > 0 && framesWritten > 0
            ? TimeSpan.FromSeconds((double)framesWritten / recordedSampleRate)
            : TimeSpan.Zero;
        return new WavRecordingStatus(
            Volatile.Read(ref recordingActive) == 1,
            activeFilePath,
            lastSavedFilePath,
            dataBytesWritten,
            duration,
            lastError);
    }

    private static FileStream OpenUniqueWaveFileStream(string directory, DateTimeOffset timestamp, out string filePath)
    {
        var baseName = string.Create(CultureInfo.InvariantCulture, $"recording-{timestamp:yyyyMMdd-HHmmss}");
        for (var suffix = 1; suffix <= 999; suffix++)
        {
            var candidateName = suffix == 1
                ? $"{baseName}.wav"
                : string.Create(CultureInfo.InvariantCulture, $"{baseName}-{suffix}.wav");
            var candidatePath = Path.Combine(directory, candidateName);
            try
            {
                var stream = new FileStream(candidatePath, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.Read, bufferSize: 65536);
                filePath = candidatePath;
                return stream;
            }
            catch (IOException) when (suffix < 999)
            {
            }
        }

        throw new IOException("Could not allocate a unique WAV recording filename.");
    }

    private static void WriteWaveHeader(Stream stream, int sampleRate, int channels, long dataBytes)
    {
        Span<byte> header = stackalloc byte[WaveHeaderBytes];
        FillWaveHeader(header, sampleRate, channels, dataBytes);
        stream.Write(header);
    }

    private static void PatchWaveHeader(Stream stream, int sampleRate, int channels, long dataBytes)
    {
        Span<byte> header = stackalloc byte[WaveHeaderBytes];
        FillWaveHeader(header, sampleRate, channels, dataBytes);
        stream.Seek(0, SeekOrigin.Begin);
        stream.Write(header);
        stream.Seek(0, SeekOrigin.End);
    }

    private static void FillWaveHeader(Span<byte> header, int sampleRate, int channels, long dataBytes)
    {
        var clampedDataBytes = (uint)Math.Clamp(dataBytes, 0L, MaxWavDataBytes);
        var riffSize = checked(36u + clampedDataBytes);
        var blockAlign = checked((ushort)(channels * 2));
        var byteRate = checked((uint)(sampleRate * blockAlign));

        "RIFF"u8.CopyTo(header[0..4]);
        BinaryPrimitives.WriteUInt32LittleEndian(header[4..8], riffSize);
        "WAVE"u8.CopyTo(header[8..12]);
        "fmt "u8.CopyTo(header[12..16]);
        BinaryPrimitives.WriteUInt32LittleEndian(header[16..20], 16u);
        BinaryPrimitives.WriteUInt16LittleEndian(header[20..22], 1);
        BinaryPrimitives.WriteUInt16LittleEndian(header[22..24], checked((ushort)channels));
        BinaryPrimitives.WriteUInt32LittleEndian(header[24..28], checked((uint)sampleRate));
        BinaryPrimitives.WriteUInt32LittleEndian(header[28..32], byteRate);
        BinaryPrimitives.WriteUInt16LittleEndian(header[32..34], blockAlign);
        BinaryPrimitives.WriteUInt16LittleEndian(header[34..36], 16);
        "data"u8.CopyTo(header[36..40]);
        BinaryPrimitives.WriteUInt32LittleEndian(header[40..44], clampedDataBytes);
    }

    private static void TryDeleteEmptyFile(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
        catch (Exception)
        {
        }
    }
}
