// SPDX-License-Identifier: GPL-3.0-or-later

using System.Text;
using WinAirReceiver.Audio;
using WinAirReceiver.Control;
using WinAirReceiver.Diagnostics;
using WinAirReceiver.Network;
using WinAirReceiver.Playback;

namespace WinAirReceiver.Windows;

internal static class ReceiverDiagnostics
{
    public static ReceiverDiagnosticsSnapshot Capture(
        ReceiverHost receiverHost,
        WindowsReceiverSettings settings,
        string settingsPath,
        NotificationRegistrationState? notificationRegistration = null)
    {
        IReadOnlyList<NetworkInterfaceCandidate> networkCandidates = Array.Empty<NetworkInterfaceCandidate>();
        string? networkError = null;
        try
        {
            networkCandidates = NetworkInterfaceSelector.GetCandidates(settings.InterfaceAddress);
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
        {
            networkError = ex.Message;
        }

        IReadOnlyList<WasapiAudioDeviceInfo> audioDevices = Array.Empty<WasapiAudioDeviceInfo>();
        string? audioDeviceError = null;
        try
        {
            audioDevices = OperatingSystem.IsWindows()
                ? WasapiAudioDeviceEnumerator.GetActiveRenderDevices()
                : Array.Empty<WasapiAudioDeviceInfo>();
        }
        catch (Exception ex) when (ex is InvalidOperationException
            or InvalidCastException
            or System.Runtime.InteropServices.COMException
            or System.ComponentModel.Win32Exception
            or UnauthorizedAccessException)
        {
            audioDeviceError = ex.Message;
        }

        return new ReceiverDiagnosticsSnapshot(
            DateTimeOffset.Now,
            receiverHost.State,
            receiverHost.LastError,
            receiverHost.LogPath,
            receiverHost.LocalAddress,
            settingsPath,
            settings,
            networkCandidates,
            networkError,
            audioDevices,
            audioDeviceError,
            DiscoveryDiagnosticsRunner.Capture(receiverHost, settings),
            notificationRegistration ?? NotificationRegistrationState.NotAttempted(portableMode: false, portableReason: null),
            receiverHost.NowPlaying,
            receiverHost.RemoteControlStatus,
            receiverHost.CapturePipelineMetrics(),
            receiverHost.GetPipelineMetricsHistory());
    }

    public static string FormatSummary(ReceiverDiagnosticsSnapshot snapshot)
    {
        var builder = new StringBuilder();
        builder.AppendLine("WinAirReceiver Diagnostics");
        builder.AppendLine();
        builder.AppendLine($"Captured: {snapshot.CapturedAt:yyyy-MM-dd HH:mm:ss zzz}");
        builder.AppendLine($"State: {snapshot.State}");
        builder.AppendLine($"Settings version: {snapshot.Settings.SettingsVersion}");
        builder.AppendLine($"Receiver name: {snapshot.Settings.ReceiverName}");
        builder.AppendLine($"RTSP port: {snapshot.Settings.RtspPort}");
        builder.AppendLine($"Local web service: {(snapshot.Settings.LocalWebServiceEnabled ? "enabled" : "disabled")}");
        builder.AppendLine($"HTTP port: {snapshot.Settings.HttpPort}");
        builder.AppendLine($"File upload: {(snapshot.Settings.FileUploadEnabled ? "enabled" : "disabled")}");
        builder.AppendLine($"Status page: {(snapshot.Settings.StatusPageEnabled ? "enabled" : "disabled")}");
        builder.AppendLine($"Notifications fault toast: {(snapshot.Settings.NotificationFaultEnabled ? "enabled" : "disabled")}");
        builder.AppendLine($"Notifications disconnect toast: {(snapshot.Settings.NotificationUnexpectedDisconnectEnabled ? "enabled" : "disabled")}");
        builder.AppendLine($"Notifications connect toast: {(snapshot.Settings.NotificationSenderConnectedEnabled ? "enabled" : "disabled")}");
        builder.AppendLine($"Notifications available: {(snapshot.NotificationRegistration.NotificationsAvailable ? "yes" : "no")}");
        builder.AppendLine($"Notifications portable mode: {(snapshot.NotificationRegistration.PortableMode ? "yes" : "no")}");
        if (!string.IsNullOrWhiteSpace(snapshot.NotificationRegistration.Info))
        {
            builder.AppendLine($"Notifications info: {snapshot.NotificationRegistration.Info}");
        }

        if (!string.IsNullOrWhiteSpace(snapshot.NotificationRegistration.Error))
        {
            builder.AppendLine($"Notifications registration issue: {snapshot.NotificationRegistration.Error}");
        }

        builder.AppendLine($"Receive folder: {snapshot.Settings.ReceiveFolder}");
        builder.AppendLine($"Upload limit: {FormatBytes(snapshot.Settings.MaxUploadBytes)}");
        builder.AppendLine($"Concurrent upload cap: {snapshot.Settings.MaxConcurrentUploads}");
        builder.AppendLine($"Selected interface: {snapshot.LocalAddress?.ToString() ?? "(not running)"}");
        builder.AppendLine($"Configured interface: {snapshot.Settings.InterfaceAddress ?? "(auto)"}");
        builder.AppendLine($"Data folder: {snapshot.Settings.ConfigDirectory}");
        builder.AppendLine($"Settings file: {snapshot.SettingsPath}");
        builder.AppendLine($"Current log: {snapshot.LogPath ?? "(none)"}");
        builder.AppendLine($"External RAOP key configured: {!string.IsNullOrWhiteSpace(snapshot.Settings.RaopKeyFile)}");
        builder.AppendLine($"Bundled RAOP compatibility key: {string.IsNullOrWhiteSpace(snapshot.Settings.RaopKeyFile)}");
        builder.AppendLine($"AirPlay password configured: {!string.IsNullOrWhiteSpace(snapshot.Settings.AirPlayPassword)}");
        builder.AppendLine($"AirPlay password protected at rest: {!string.IsNullOrWhiteSpace(snapshot.Settings.ProtectedAirPlayPassword)}");
        builder.AppendLine($"MQTT events: {(snapshot.Settings.MqttEnabled ? "enabled" : "disabled")}");
        builder.AppendLine($"MQTT broker configured: {!string.IsNullOrWhiteSpace(snapshot.Settings.MqttBrokerHost)}");
        builder.AppendLine($"MQTT username configured: {!string.IsNullOrWhiteSpace(snapshot.Settings.MqttUsername)}");
        builder.AppendLine($"MQTT password protected at rest: {!string.IsNullOrWhiteSpace(snapshot.Settings.ProtectedMqttPassword)}");
        if (snapshot.Settings.ValidationWarnings.Count > 0)
        {
            builder.AppendLine("Settings warnings:");
            foreach (var warning in snapshot.Settings.ValidationWarnings)
            {
                builder.AppendLine($"  - {warning}");
            }
        }

        builder.AppendLine($"Audio output: {FormatAudioOutput(snapshot)}");
        builder.AppendLine($"DACP remote control: {FormatRemoteControlSummary(snapshot.RemoteControl)}");
        if (!string.IsNullOrWhiteSpace(snapshot.LastError))
        {
            builder.AppendLine($"Last error: {snapshot.LastError}");
        }

        builder.AppendLine();
        builder.Append(FormatPipelineMetrics(snapshot.PipelineMetrics));

        builder.AppendLine();
        builder.Append(FormatDiscoveryFindings(snapshot.DiscoveryFindings));

        builder.AppendLine();
        builder.Append(FormatNowPlaying(snapshot.NowPlaying));

        builder.AppendLine();
        builder.AppendLine("Network interfaces:");
        if (!string.IsNullOrWhiteSpace(snapshot.NetworkError))
        {
            builder.AppendLine($"  Error: {snapshot.NetworkError}");
        }
        else if (snapshot.NetworkCandidates.Count == 0)
        {
            builder.AppendLine("  No local IP interfaces found.");
        }
        else
        {
            foreach (var candidate in snapshot.NetworkCandidates)
            {
                var marker = candidate.IsSelected ? "*" : " ";
                var interfaceIndex = candidate.InterfaceIndex.HasValue
                    ? string.Create(System.Globalization.CultureInfo.InvariantCulture, $", ifIndex={candidate.InterfaceIndex.Value}")
                    : string.Empty;
                builder.AppendLine(
                    $" {marker} {candidate.Address} ({candidate.AddressFamily}{interfaceIndex}) - {candidate.InterfaceName} - {candidate.Reason}");
            }
        }

        builder.AppendLine();
        builder.AppendLine("Audio output devices:");
        if (!string.IsNullOrWhiteSpace(snapshot.AudioDeviceError))
        {
            builder.AppendLine($"  Error: {snapshot.AudioDeviceError}");
        }
        else if (snapshot.AudioDevices.Count == 0)
        {
            builder.AppendLine("  No active render devices found.");
        }
        else
        {
            foreach (var device in snapshot.AudioDevices)
            {
                var marker = device.IsDefault ? "*" : " ";
                var selected = !snapshot.Settings.FollowDefaultAudioOutputDevice
                    && string.Equals(snapshot.Settings.AudioOutputDeviceId, device.Id, StringComparison.Ordinal)
                    ? " selected"
                    : string.Empty;
                builder.AppendLine($" {marker} {device.Name}{selected}");
            }
        }

        return builder.ToString();
    }

    public static string FormatDiscoveryFindings(IReadOnlyList<WinAirReceiver.Diagnostics.DiscoveryFinding> findings)
    {
        var builder = new StringBuilder();
        builder.AppendLine("Discovery self-diagnosis:");
        foreach (var finding in findings)
        {
            var fix = string.IsNullOrWhiteSpace(finding.FixAction) ? string.Empty : $" (fix: {finding.FixAction})";
            builder.AppendLine($"  [{finding.Severity}] {finding.Id}: {finding.Message}{fix}");
        }

        return builder.ToString();
    }

    public static string FormatNowPlaying(NowPlayingState state)
    {
        var builder = new StringBuilder();
        builder.AppendLine("Now playing:");

        if (state.UpdatedAt == DateTimeOffset.MinValue
            && string.IsNullOrWhiteSpace(state.Title)
            && state.Progress is null
            && state.Volume is null
            && state.ArtworkByteCount == 0)
        {
            builder.AppendLine("  No active metadata.");
            return builder.ToString();
        }

        builder.AppendLine($"  Title: {FormatNullable(state.Title)}");
        builder.AppendLine($"  Artist: {FormatNullable(state.Artist)}");
        builder.AppendLine($"  Album: {FormatNullable(state.Album)}");
        builder.AppendLine($"  Genre: {FormatNullable(state.Genre)}");
        builder.AppendLine($"  Composer: {FormatNullable(state.Composer)}");
        builder.AppendLine($"  Position: {FormatProgress(state.Progress)}");
        builder.AppendLine($"  Volume: {FormatVolume(state.Volume)}");
        builder.AppendLine($"  Artwork: {FormatArtwork(state)}");
        builder.AppendLine($"  Updated: {state.UpdatedAt:yyyy-MM-dd HH:mm:ss zzz}");
        return builder.ToString();
    }

    public static string FormatPipelineMetrics(PipelineMetricsSnapshot metrics)
    {
        var builder = new StringBuilder();
        builder.AppendLine("Pipeline metrics:");
        builder.AppendLine($"  Packets received: {metrics.PacketsReceived}");
        builder.AppendLine($"  Packets lost: {metrics.PacketsLost}");
        builder.AppendLine($"  Jitter: {FormatMilliseconds(metrics.JitterMilliseconds)}");
        builder.AppendLine($"  Buffer occupancy: {FormatFrames(metrics.BufferOccupancyFrames)}");
        builder.AppendLine($"  Decode errors: {metrics.DecodeErrors}");
        builder.AppendLine($"  Underruns: {metrics.Underruns}");
        builder.AppendLine($"  Sampled: {metrics.CapturedAt:yyyy-MM-dd HH:mm:ss zzz}");
        return builder.ToString();
    }

    public static string FormatTroubleshootingHints(ReceiverDiagnosticsSnapshot snapshot)
    {
        var builder = new StringBuilder();
        builder.AppendLine("Network and firewall checks");
        builder.AppendLine();
        builder.Append(FormatDiscoveryFindings(snapshot.DiscoveryFindings));
        builder.AppendLine();
        builder.AppendLine("- Keep the iPhone and Windows PC on the same Wi-Fi/VLAN. Guest Wi-Fi or AP isolation can block AirPlay discovery.");
        builder.AppendLine("- Allow WinAirReceiver.Windows.exe on Private networks in Windows Defender Firewall.");
        builder.AppendLine($"- RTSP uses TCP {snapshot.Settings.RtspPort}; mDNS uses UDP 5353; RTP audio uses UDP ports allocated during SETUP.");
        builder.AppendLine($"- If local web service is enabled, file upload/status HTTP uses TCP {snapshot.Settings.HttpPort}.");
        builder.AppendLine("- File upload is unauthenticated on the LAN; leave it off on networks you do not trust.");
        builder.AppendLine("- If iPhone discovery works but playback never connects, check whether the firewall rule points at the exact exe path you launched.");
        builder.AppendLine("- If logs show mDNS responses but no RTSP client connection, restart the receiver, toggle the iPhone AirPlay route, and recheck the firewall prompt.");
        builder.AppendLine("- If Apple devices report that they cannot connect, clear any invalid external RAOP key file setting to use the bundled compatibility key. Key material is never included in diagnostics exports.");
        builder.AppendLine("- If AirPlay password is enabled, reselect the receiver on the sender and enter the current password when prompted.");
        builder.AppendLine("- Automatic network selection can publish on multiple eligible private IPv4 interfaces; set a configured interface to pin discovery/playback to one local address.");
        builder.AppendLine("- The tray host restarts discovery and RTSP sockets after Windows reports network address or availability changes.");
        builder.AppendLine("- IPv6 interface binding is explicit-only in this preview; automatic network selection keeps the validated IPv4 path.");
        builder.AppendLine("- If audio is silent, use the output-device menu to try Windows default output first, then a fixed active output device.");
        builder.AppendLine("- If an output device was unplugged, reconnect it or switch back to Windows default output and restart playback from the iPhone.");
        builder.AppendLine("- Tray remote-control commands require the sender to advertise a matching _dacp._tcp service while AirPlay playback is active.");
        return builder.ToString();
    }

    public static string FormatRemoteControl(DacpRemoteControlStatus status)
    {
        var builder = new StringBuilder();
        builder.AppendLine("DACP remote control:");
        builder.AppendLine($"  Session: {(status.HasSession ? "available" : "not available")}");
        builder.AppendLine($"  Remote IP: {FormatNullable(status.RemoteIp)}");
        builder.AppendLine($"  Session updated: {FormatNullableDateTime(status.SessionUpdatedAt)}");
        builder.AppendLine($"  DACP-ID length: {status.DacpIdLength?.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? "(none)"}");
        builder.AppendLine($"  Active-Remote length: {status.ActiveRemoteLength?.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? "(none)"}");
        builder.AppendLine($"  Last command: {FormatNullable(status.LastCommand)}");
        builder.AppendLine($"  Last command time: {FormatNullableDateTime(status.LastCommandAt)}");
        builder.AppendLine($"  Last command result: {FormatNullableBool(status.LastCommandSucceeded)}");
        builder.AppendLine($"  Last endpoint: {FormatNullable(status.LastEndpoint)}");
        builder.AppendLine($"  Last status code: {status.LastStatusCode?.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? "(none)"}");
        builder.AppendLine($"  Last error: {FormatNullable(status.LastError)}");
        return builder.ToString();
    }

    private static string FormatAudioOutput(ReceiverDiagnosticsSnapshot snapshot)
    {
        if (snapshot.Settings.FollowDefaultAudioOutputDevice)
        {
            var defaultDevice = snapshot.AudioDevices.FirstOrDefault(static d => d.IsDefault);
            return defaultDevice is null ? "Windows default" : $"Windows default ({defaultDevice.Name})";
        }

        if (string.IsNullOrWhiteSpace(snapshot.Settings.AudioOutputDeviceId))
        {
            return "Selected device (missing id)";
        }

        var selectedDevice = snapshot.AudioDevices.FirstOrDefault(
            d => string.Equals(d.Id, snapshot.Settings.AudioOutputDeviceId, StringComparison.Ordinal));
        return selectedDevice is null ? "Selected device (not currently active)" : selectedDevice.Name;
    }

    private static string FormatRemoteControlSummary(DacpRemoteControlStatus status)
    {
        if (!status.HasSession)
        {
            return "waiting for active AirPlay sender";
        }

        if (status.LastCommandSucceeded.HasValue)
        {
            var result = status.LastCommandSucceeded.Value ? "last command succeeded" : "last command failed";
            return $"available ({result})";
        }

        return "available";
    }

    private static string FormatNullable(string? value)
    {
        return string.IsNullOrWhiteSpace(value) ? "(none)" : value;
    }

    private static string FormatMilliseconds(double? value)
    {
        return value.HasValue
            ? string.Create(System.Globalization.CultureInfo.InvariantCulture, $"{value.Value:0.###} ms")
            : "(not yet measured)";
    }

    private static string FormatFrames(int? value)
    {
        return value.HasValue
            ? string.Create(System.Globalization.CultureInfo.InvariantCulture, $"{value.Value} frames")
            : "(not available)";
    }

    private static string FormatNullableDateTime(DateTimeOffset? value)
    {
        return value.HasValue ? value.Value.ToString("yyyy-MM-dd HH:mm:ss zzz") : "(none)";
    }

    private static string FormatNullableBool(bool? value)
    {
        return value.HasValue ? value.Value.ToString() : "(none)";
    }

    private static string FormatProgress(NowPlayingProgress? progress)
    {
        if (progress is null)
        {
            return "(none)";
        }

        return $"{FormatTimeSpan(progress.Position)} / {FormatTimeSpan(progress.Duration)}";
    }

    private static string FormatVolume(NowPlayingVolume? volume)
    {
        if (volume is null)
        {
            return "(none)";
        }

        var decibels = volume.Decibels.HasValue
            ? string.Create(System.Globalization.CultureInfo.InvariantCulture, $"{volume.Decibels.Value:0.##} dB")
            : "(unknown dB)";
        var muted = volume.Muted.HasValue ? (volume.Muted.Value ? "muted" : "not muted") : "mute unknown";
        return $"{decibels}, {muted}";
    }

    private static string FormatArtwork(NowPlayingState state)
    {
        if (state.ArtworkByteCount == 0)
        {
            return "(none)";
        }

        return $"{state.ArtworkMimeType ?? "image"} ({FormatBytes(state.ArtworkByteCount)})";
    }

    private static string FormatTimeSpan(TimeSpan value)
    {
        return value.TotalHours >= 1
            ? value.ToString(@"h\:mm\:ss", System.Globalization.CultureInfo.InvariantCulture)
            : value.ToString(@"m\:ss", System.Globalization.CultureInfo.InvariantCulture);
    }

    private static string FormatBytes(long bytes)
    {
        string[] units = ["B", "KB", "MB", "GB"];
        var value = (double)bytes;
        var unitIndex = 0;
        while (value >= 1024 && unitIndex < units.Length - 1)
        {
            value /= 1024;
            unitIndex++;
        }

        return string.Create(System.Globalization.CultureInfo.InvariantCulture, $"{value:0.##} {units[unitIndex]}");
    }
}
