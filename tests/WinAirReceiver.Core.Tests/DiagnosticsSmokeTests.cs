// SPDX-License-Identifier: GPL-3.0-or-later

using WinAirReceiver.Diagnostics;

namespace WinAirReceiver.Core.Tests;

public static class DiagnosticsSmokeTests
{
    public static bool DeletesStructuredLogsOlderThanDefaultRetention()
    {
        var directory = Path.Combine(Path.GetTempPath(), "WinAirReceiver.Core.Tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);

        try
        {
            var now = DateTimeOffset.UtcNow;
            var expiredLog = Path.Combine(directory, "winaireceiver-windows-expired.jsonl");
            var retainedLog = Path.Combine(directory, "winaireceiver-poc-retained.jsonl");
            var unrelatedJsonl = Path.Combine(directory, "other-expired.jsonl");

            File.WriteAllText(expiredLog, "{}");
            File.WriteAllText(retainedLog, "{}");
            File.WriteAllText(unrelatedJsonl, "{}");

            File.SetLastWriteTimeUtc(expiredLog, (now - StructuredLogRetention.DefaultRetention - TimeSpan.FromMinutes(1)).UtcDateTime);
            File.SetLastWriteTimeUtc(retainedLog, (now - StructuredLogRetention.DefaultRetention + TimeSpan.FromMinutes(1)).UtcDateTime);
            File.SetLastWriteTimeUtc(unrelatedJsonl, (now - StructuredLogRetention.DefaultRetention - TimeSpan.FromDays(1)).UtcDateTime);

            StructuredLogRetention.Cleanup(directory, now: now);

            return StructuredLogRetention.DefaultRetention == TimeSpan.FromDays(5)
                && !File.Exists(expiredLog)
                && File.Exists(retainedLog)
                && File.Exists(unrelatedJsonl);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }
}
