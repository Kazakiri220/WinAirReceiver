// SPDX-License-Identifier: GPL-3.0-or-later

using WinAirReceiver.Diagnostics;

namespace WinAirReceiver.Windows;

internal sealed class WindowsStructuredLogger : IStructuredLogger, IDisposable
{
    private readonly object gate = new();
    private readonly StreamWriter writer;
    private bool disposed;

    public WindowsStructuredLogger(string configDirectory)
    {
        Directory.CreateDirectory(configDirectory);
        StructuredLogRetention.Cleanup(configDirectory);
        LogPath = Path.Combine(configDirectory, $"winaireceiver-windows-{DateTimeOffset.Now:yyyyMMdd-HHmmss}.jsonl");
        writer = new StreamWriter(File.Open(LogPath, FileMode.CreateNew, FileAccess.Write, FileShare.Read))
        {
            AutoFlush = true
        };
    }

    public string LogPath { get; }

    public void Log(
        string level,
        string stage,
        string @event,
        IReadOnlyDictionary<string, object?>? details = null,
        string? sessionId = null,
        string? remoteIp = null)
    {
        var line = JsonLineLogFormatter.Format(new StructuredLogEvent(
            DateTimeOffset.UtcNow,
            level,
            stage,
            sessionId,
            remoteIp,
            @event,
            details ?? new Dictionary<string, object?>()));

        lock (gate)
        {
            if (disposed)
            {
                return;
            }

            writer.WriteLine(line);
        }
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
            writer.Dispose();
        }
    }
}
