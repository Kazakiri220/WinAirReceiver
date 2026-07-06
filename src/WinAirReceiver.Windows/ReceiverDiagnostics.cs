// SPDX-License-Identifier: GPL-3.0-or-later

using System.Text;
using WinAirReceiver.Audio;
using WinAirReceiver.Network;
using WinAirReceiver.Playback;

namespace WinAirReceiver.Windows;

internal static class ReceiverDiagnostics
{
    public static ReceiverDiagnosticsSnapshot Capture(
        ReceiverHost receiverHost,
        WindowsReceiverSettings settings,
        string settingsPath)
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
            receiverHost.NowPlaying);
    }

    public static string FormatSummary(ReceiverDiagnosticsSnapshot snapshot)
    {
        var builder = new StringBuilder();
        builder.AppendLine("WinAirReceiver Diagnostics");
        builder.AppendLine();
        builder.AppendLine($"Captured: {snapshot.CapturedAt:yyyy-MM-dd HH:mm:ss zzz}");
        builder.AppendLine($"State: {snapshot.State}");
        builder.AppendLine($"Receiver name: {snapshot.Settings.ReceiverName}");
        builder.AppendLine($"RTSP port: {snapshot.Settings.RtspPort}");
        builder.AppendLine($"Selected interface: {snapshot.LocalAddress?.ToString() ?? "(not running)"}");
        builder.AppendLine($"Configured interface: {snapshot.Settings.InterfaceAddress ?? "(auto)"}");
        builder.AppendLine($"Data folder: {snapshot.Settings.ConfigDirectory}");
        builder.AppendLine($"Settings file: {snapshot.SettingsPath}");
        builder.AppendLine($"Current log: {snapshot.LogPath ?? "(none)"}");
        builder.AppendLine($"RAOP key configured: {!string.IsNullOrWhiteSpace(snapshot.Settings.RaopKeyFile)}");
        builder.AppendLine($"Audio output: {FormatAudioOutput(snapshot)}");
        if (!string.IsNullOrWhiteSpace(snapshot.LastError))
        {
            builder.AppendLine($"Last error: {snapshot.LastError}");
        }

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
            builder.AppendLine("  No IPv4 interfaces found.");
        }
        else
        {
            foreach (var candidate in snapshot.NetworkCandidates)
            {
                var marker = candidate.IsSelected ? "*" : " ";
                builder.AppendLine(
                    $" {marker} {candidate.Address} - {candidate.InterfaceName} - {candidate.Reason}");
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

    public static string FormatTroubleshootingHints(ReceiverDiagnosticsSnapshot snapshot)
    {
        var builder = new StringBuilder();
        builder.AppendLine("Network and firewall checks");
        builder.AppendLine();
        builder.AppendLine("- Keep the iPhone and Windows PC on the same Wi-Fi/VLAN. Guest Wi-Fi or AP isolation can block AirPlay discovery.");
        builder.AppendLine("- Allow WinAirReceiver.Windows.exe on Private networks in Windows Defender Firewall.");
        builder.AppendLine($"- RTSP uses TCP {snapshot.Settings.RtspPort}; mDNS uses UDP 5353; RTP audio uses UDP ports allocated during SETUP.");
        builder.AppendLine("- If iPhone discovery works but playback never connects, check whether the firewall rule points at the exact exe path you launched.");
        builder.AppendLine("- If logs show mDNS responses but no RTSP client connection, restart the receiver, toggle the iPhone AirPlay route, and recheck the firewall prompt.");
        builder.AppendLine("- If Apple devices report that they cannot connect, confirm the local RAOP key is configured. The key itself is never included in diagnostics exports.");
        builder.AppendLine("- If audio is silent, use the output-device menu to try Windows default output first, then a fixed active output device.");
        builder.AppendLine("- If an output device was unplugged, reconnect it or switch back to Windows default output and restart playback from the iPhone.");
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

    private static string FormatNullable(string? value)
    {
        return string.IsNullOrWhiteSpace(value) ? "(none)" : value;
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
