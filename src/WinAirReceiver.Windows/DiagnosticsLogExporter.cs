// SPDX-License-Identifier: GPL-3.0-or-later

using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json;
using WinAirReceiver.Diagnostics;
using WinAirReceiver.Playback;

namespace WinAirReceiver.Windows;

internal static class DiagnosticsLogExporter
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = true
    };

    public static void Export(string destinationZipPath, ReceiverDiagnosticsSnapshot snapshot)
    {
        var destinationDirectory = Path.GetDirectoryName(destinationZipPath);
        if (!string.IsNullOrWhiteSpace(destinationDirectory))
        {
            Directory.CreateDirectory(destinationDirectory);
        }

        if (File.Exists(destinationZipPath))
        {
            File.Delete(destinationZipPath);
        }

        using var archive = ZipFile.Open(destinationZipPath, ZipArchiveMode.Create);
        AddTextEntry(archive, "diagnostics-summary.txt", ReceiverDiagnostics.FormatSummary(snapshot));
        AddTextEntry(archive, "troubleshooting-hints.txt", ReceiverDiagnostics.FormatTroubleshootingHints(snapshot));
        AddTextEntry(archive, "settings-redacted.json", JsonSerializer.Serialize(CreateRedactedSettings(snapshot.Settings), JsonOptions));
        AddTextEntry(archive, "discovery-diagnosis.json", JsonSerializer.Serialize(snapshot.DiscoveryFindings, JsonOptions));
        AddTextEntry(archive, "now-playing.json", JsonSerializer.Serialize(CreateRedactedNowPlaying(snapshot.NowPlaying), JsonOptions));
        AddTextEntry(archive, "remote-control.json", JsonSerializer.Serialize(snapshot.RemoteControl, JsonOptions));
        AddTextEntry(
            archive,
            "pipeline-metrics.json",
            JsonLineLogFormatter.RedactJsonLine(JsonSerializer.Serialize(new
            {
                snapshot.PipelineMetrics,
                History = snapshot.PipelineMetricsHistory
            }, JsonOptions)));

        if (Directory.Exists(snapshot.Settings.ConfigDirectory))
        {
            foreach (var logPath in Directory.EnumerateFiles(snapshot.Settings.ConfigDirectory, "winaireceiver-*.jsonl")
                         .OrderBy(static p => p, StringComparer.OrdinalIgnoreCase))
            {
                AddRedactedLogFileEntry(archive, logPath, Path.Combine("logs", Path.GetFileName(logPath)));
            }
        }
    }

    private static object CreateRedactedSettings(WindowsReceiverSettings settings)
    {
        return new
        {
            settings.SettingsVersion,
            settings.ReceiverName,
            settings.RtspPort,
            settings.LocalWebServiceEnabled,
            settings.FileUploadEnabled,
            settings.ShortcutPullEnabled,
            ShortcutPullKeyProtected = !string.IsNullOrWhiteSpace(settings.ProtectedShortcutPullKey),
            settings.StatusPageEnabled,
            settings.NotificationFaultEnabled,
            settings.NotificationUnexpectedDisconnectEnabled,
            settings.NotificationSenderConnectedEnabled,
            settings.HttpPort,
            settings.ReceiveFolder,
            settings.MaxUploadBytes,
            settings.MaxConcurrentUploads,
            settings.InterfaceAddress,
            settings.ConfigDirectory,
            RaopKeyConfigured = !string.IsNullOrWhiteSpace(settings.RaopKeyFile),
            BundledRaopCompatibilityKey = string.IsNullOrWhiteSpace(settings.RaopKeyFile),
            settings.ValidationWarnings,
            AirPlayPasswordConfigured = !string.IsNullOrWhiteSpace(settings.AirPlayPassword),
            AirPlayPasswordProtected = !string.IsNullOrWhiteSpace(settings.ProtectedAirPlayPassword),
            settings.MqttEnabled,
            MqttBrokerConfigured = !string.IsNullOrWhiteSpace(settings.MqttBrokerHost),
            MqttUsernameConfigured = !string.IsNullOrWhiteSpace(settings.MqttUsername),
            MqttPasswordProtected = !string.IsNullOrWhiteSpace(settings.ProtectedMqttPassword),
            settings.MqttBrokerPort,
            settings.AudioOutputDeviceId,
            settings.AudioOutputDeviceName,
            settings.FollowDefaultAudioOutputDevice,
            settings.LocalVolumePercent,
            settings.LocalMuted,
            settings.StartReceiverOnLaunch,
            settings.UiLanguage,
            settings.UiTheme
        };
    }

    private static object CreateRedactedNowPlaying(NowPlayingState nowPlaying)
    {
        return new
        {
            nowPlaying.UpdatedAt,
            nowPlaying.Title,
            nowPlaying.Artist,
            nowPlaying.Album,
            nowPlaying.Genre,
            nowPlaying.Composer,
            Progress = nowPlaying.Progress is null
                ? null
                : new
                {
                    nowPlaying.Progress.StartRtpTime,
                    nowPlaying.Progress.CurrentRtpTime,
                    nowPlaying.Progress.EndRtpTime,
                    nowPlaying.Progress.SampleRate,
                    PositionSeconds = nowPlaying.Progress.Position.TotalSeconds,
                    DurationSeconds = nowPlaying.Progress.Duration.TotalSeconds
                },
            Volume = nowPlaying.Volume is null
                ? null
                : new
                {
                    nowPlaying.Volume.Decibels,
                    nowPlaying.Volume.Muted
                },
            Artwork = new
            {
                MimeType = nowPlaying.ArtworkMimeType,
                Bytes = nowPlaying.ArtworkByteCount,
                Sha256 = ComputeSha256(nowPlaying.ArtworkBytes)
            }
        };
    }

    private static string? ComputeSha256(byte[]? bytes)
    {
        if (bytes is null || bytes.Length == 0)
        {
            return null;
        }

        return Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();
    }

    private static void AddTextEntry(ZipArchive archive, string entryName, string text)
    {
        var entry = archive.CreateEntry(entryName, CompressionLevel.Optimal);
        using var stream = entry.Open();
        using var writer = new StreamWriter(stream);
        writer.Write(text);
    }

    private static void AddRedactedLogFileEntry(ZipArchive archive, string filePath, string entryName)
    {
        var entry = archive.CreateEntry(entryName, CompressionLevel.Optimal);
        using var source = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        using var reader = new StreamReader(source);
        using var target = entry.Open();
        using var writer = new StreamWriter(target);
        while (reader.ReadLine() is { } line)
        {
            writer.WriteLine(JsonLineLogFormatter.RedactJsonLine(line));
        }
    }
}
