// SPDX-License-Identifier: GPL-3.0-or-later

using WinAirReceiver.Diagnostics;

namespace WinAirReceiver.Poc.Diagnostics;

internal sealed class PocStructuredLogger : IStructuredLogger, IDisposable
{
    private readonly object gate = new();
    private readonly StreamWriter? writer;

    public PocStructuredLogger(string? configDirectory)
    {
        if (string.IsNullOrWhiteSpace(configDirectory))
        {
            return;
        }

        Directory.CreateDirectory(configDirectory);
        StructuredLogRetention.Cleanup(configDirectory);
        var path = Path.Combine(configDirectory, $"winaireceiver-poc-{DateTimeOffset.Now:yyyyMMdd-HHmmss}.jsonl");
        writer = new StreamWriter(File.Open(path, FileMode.CreateNew, FileAccess.Write, FileShare.Read))
        {
            AutoFlush = true
        };
        LogPath = path;
    }

    public string? LogPath { get; }

    public void Log(string level, string stage, string @event, IReadOnlyDictionary<string, object?>? details = null, string? sessionId = null, string? remoteIp = null)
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
            Console.WriteLine(line);
            writer?.WriteLine(line);
        }
    }

    public void Dispose()
    {
        writer?.Dispose();
    }
}
