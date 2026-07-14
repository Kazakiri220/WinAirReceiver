// SPDX-License-Identifier: GPL-3.0-or-later

namespace WinAirReceiver.Diagnostics;

public sealed record PipelineMetricsSnapshot(
    DateTimeOffset CapturedAt,
    long PacketsReceived,
    long PacketsLost,
    double? JitterMilliseconds,
    int? BufferOccupancyFrames,
    long DecodeErrors,
    long Underruns);

public interface IPipelineMetricsSink
{
    void RecordPacketReceived(long count = 1);

    void RecordPacketLost(long count = 1);

    void RecordDecodeError(long count = 1);

    void RecordUnderrun(long count = 1);

    void UpdateJitter(TimeSpan? jitter);

    void UpdateBufferOccupancy(int? frames);
}

public sealed class PipelineMetricsRecorder : IPipelineMetricsSink
{
    private const long UnknownGauge = -1;
    private readonly PipelineMetricsHistory history;
    private long packetsReceived;
    private long packetsLost;
    private long jitterTicks = UnknownGauge;
    private long bufferOccupancyFrames = UnknownGauge;
    private long decodeErrors;
    private long underruns;

    public PipelineMetricsRecorder(int historyCapacity = 120)
    {
        history = new PipelineMetricsHistory(historyCapacity);
    }

    public void RecordPacketReceived(long count = 1)
    {
        AddNonNegative(ref packetsReceived, count, nameof(count));
    }

    public void RecordPacketLost(long count = 1)
    {
        AddNonNegative(ref packetsLost, count, nameof(count));
    }

    public void RecordDecodeError(long count = 1)
    {
        AddNonNegative(ref decodeErrors, count, nameof(count));
    }

    public void RecordUnderrun(long count = 1)
    {
        AddNonNegative(ref underruns, count, nameof(count));
    }

    public void UpdateJitter(TimeSpan? jitter)
    {
        if (jitter is { } value && value < TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(jitter), "Jitter cannot be negative.");
        }

        Interlocked.Exchange(ref jitterTicks, jitter?.Ticks ?? UnknownGauge);
    }

    public void UpdateBufferOccupancy(int? frames)
    {
        if (frames is < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(frames), "Buffer occupancy cannot be negative.");
        }

        Interlocked.Exchange(ref bufferOccupancyFrames, frames ?? UnknownGauge);
    }

    public PipelineMetricsSnapshot Capture(DateTimeOffset capturedAt)
    {
        var jitter = Interlocked.Read(ref jitterTicks);
        var occupancy = Interlocked.Read(ref bufferOccupancyFrames);
        return new PipelineMetricsSnapshot(
            capturedAt,
            Interlocked.Read(ref packetsReceived),
            Interlocked.Read(ref packetsLost),
            jitter == UnknownGauge ? null : TimeSpan.FromTicks(jitter).TotalMilliseconds,
            occupancy == UnknownGauge ? null : checked((int)occupancy),
            Interlocked.Read(ref decodeErrors),
            Interlocked.Read(ref underruns));
    }

    public PipelineMetricsSnapshot Sample(DateTimeOffset capturedAt)
    {
        var snapshot = Capture(capturedAt);
        history.Add(snapshot);
        return snapshot;
    }

    public IReadOnlyList<PipelineMetricsSnapshot> GetHistory()
    {
        return history.GetSnapshots();
    }

    private static void AddNonNegative(ref long target, long count, string paramName)
    {
        if (count < 0)
        {
            throw new ArgumentOutOfRangeException(paramName, "Counter increments cannot be negative.");
        }

        if (count == 0)
        {
            return;
        }

        Interlocked.Add(ref target, count);
    }
}

public sealed class PipelineMetricsHistory
{
    private readonly object gate = new();
    private readonly PipelineMetricsSnapshot[] samples;
    private int nextIndex;
    private int count;

    public PipelineMetricsHistory(int capacity)
    {
        if (capacity <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(capacity), "History capacity must be positive.");
        }

        samples = new PipelineMetricsSnapshot[capacity];
    }

    public int Capacity => samples.Length;

    public void Add(PipelineMetricsSnapshot snapshot)
    {
        lock (gate)
        {
            samples[nextIndex] = snapshot;
            nextIndex = (nextIndex + 1) % samples.Length;
            if (count < samples.Length)
            {
                count++;
            }
        }
    }

    public IReadOnlyList<PipelineMetricsSnapshot> GetSnapshots()
    {
        lock (gate)
        {
            var result = new PipelineMetricsSnapshot[count];
            if (count == 0)
            {
                return result;
            }

            var start = count == samples.Length ? nextIndex : 0;
            for (var i = 0; i < count; i++)
            {
                result[i] = samples[(start + i) % samples.Length];
            }

            return result;
        }
    }
}
