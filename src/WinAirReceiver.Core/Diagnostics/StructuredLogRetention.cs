// SPDX-License-Identifier: GPL-3.0-or-later

namespace WinAirReceiver.Diagnostics;

public static class StructuredLogRetention
{
    public static readonly TimeSpan DefaultRetention = TimeSpan.FromDays(5);

    private const string LogFileSearchPattern = "winaireceiver-*.jsonl";

    public static void Cleanup(string? directory, TimeSpan? retention = null, DateTimeOffset? now = null)
    {
        if (string.IsNullOrWhiteSpace(directory) || !Directory.Exists(directory))
        {
            return;
        }

        var effectiveRetention = retention ?? DefaultRetention;
        if (effectiveRetention <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(retention), "Log retention must be greater than zero.");
        }

        var cutoffUtc = (now ?? DateTimeOffset.UtcNow).UtcDateTime - effectiveRetention;
        try
        {
            foreach (var logPath in Directory.EnumerateFiles(directory, LogFileSearchPattern, SearchOption.TopDirectoryOnly))
            {
                TryDeleteExpiredLog(logPath, cutoffUtc);
            }
        }
        catch (DirectoryNotFoundException)
        {
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
    }

    private static void TryDeleteExpiredLog(string logPath, DateTime cutoffUtc)
    {
        try
        {
            if (File.GetLastWriteTimeUtc(logPath) >= cutoffUtc)
            {
                return;
            }

            File.Delete(logPath);
        }
        catch (FileNotFoundException)
        {
        }
        catch (DirectoryNotFoundException)
        {
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
    }
}
