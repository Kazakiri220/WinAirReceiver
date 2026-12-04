// SPDX-License-Identifier: GPL-3.0-or-later

using WinAirReceiver.Diagnostics;

namespace WinAirReceiver.Core.Tests;

internal static class PipelineMetricsSmokeTests
{
    public static bool AccumulatesCountersAndLatestGauges()
    {
        var recorder = new PipelineMetricsRecorder(historyCapacity: 4);
        recorder.RecordPacketReceived();
        recorder.RecordPacketReceived(2);
        recorder.RecordPacketLost(3);
        recorder.RecordDecodeError();
        recorder.RecordUnderrun(2);
        recorder.UpdateJitter(TimeSpan.FromMilliseconds(12.5));
        recorder.UpdateBufferOccupancy(6174);

        var capturedAt = new DateTimeOffset(2026, 7, 11, 12, 0, 0, TimeSpan.Zero);
        var snapshot = recorder.Sample(capturedAt);
        return snapshot.CapturedAt == capturedAt
            && snapshot.PacketsReceived == 3
            && snapshot.PacketsLost == 3
            && snapshot.JitterMilliseconds == 12.5
            && snapshot.BufferOccupancyFrames == 6174
            && snapshot.DecodeErrors == 1
            && snapshot.Underruns == 2
            && recorder.GetHistory().Single() == snapshot;
    }

    public static bool ClearsNullableGaugesWithoutResettingCounters()
    {
        var recorder = new PipelineMetricsRecorder(historyCapacity: 2);
        recorder.RecordPacketReceived(5);
        recorder.UpdateJitter(TimeSpan.FromMilliseconds(3));
        recorder.UpdateBufferOccupancy(100);
        recorder.UpdateJitter(null);
        recorder.UpdateBufferOccupancy(null);

        var snapshot = recorder.Capture(DateTimeOffset.UnixEpoch);
        return snapshot.PacketsReceived == 5
            && snapshot.JitterMilliseconds is null
            && snapshot.BufferOccupancyFrames is null;
    }

    public static bool HistoryWrapsAndReturnsChronologicalWindow()
    {
        var history = new PipelineMetricsHistory(capacity: 3);
        for (var i = 0; i < 5; i++)
        {
            history.Add(new PipelineMetricsSnapshot(
                DateTimeOffset.UnixEpoch.AddSeconds(i),
                PacketsReceived: i,
                PacketsLost: 0,
                JitterMilliseconds: null,
                BufferOccupancyFrames: null,
                DecodeErrors: 0,
                Underruns: 0));
        }

        var snapshots = history.GetSnapshots();
        return snapshots.Count == 3
            && snapshots[0].PacketsReceived == 2
            && snapshots[1].PacketsReceived == 3
            && snapshots[2].PacketsReceived == 4;
    }

    public static bool RejectsInvalidMetricsInputs()
    {
        return Throws<ArgumentOutOfRangeException>(() => new PipelineMetricsHistory(0))
            && Throws<ArgumentOutOfRangeException>(() => new PipelineMetricsRecorder().RecordPacketReceived(-1))
            && Throws<ArgumentOutOfRangeException>(() => new PipelineMetricsRecorder().RecordPacketLost(-1))
            && Throws<ArgumentOutOfRangeException>(() => new PipelineMetricsRecorder().RecordDecodeError(-1))
            && Throws<ArgumentOutOfRangeException>(() => new PipelineMetricsRecorder().RecordUnderrun(-1))
            && Throws<ArgumentOutOfRangeException>(() => new PipelineMetricsRecorder().UpdateJitter(TimeSpan.FromTicks(-1)))
            && Throws<ArgumentOutOfRangeException>(() => new PipelineMetricsRecorder().UpdateBufferOccupancy(-1));
    }

    private static bool Throws<TException>(Action action)
        where TException : Exception
    {
        try
        {
            action();
            return false;
        }
        catch (TException)
        {
            return true;
        }
    }
}
