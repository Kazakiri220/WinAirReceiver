// SPDX-License-Identifier: GPL-3.0-or-later

using System.Text.Json.Serialization;
using WinAirReceiver.Configuration;

namespace WinAirReceiver.Windows;

internal sealed record WindowsReceiverSettings
{
    public int SettingsVersion { get; init; } = WindowsReceiverSettingsStore.CurrentSettingsVersion;

    public string ReceiverName { get; init; } = ReceiverDefaults.DefaultReceiverName;

    public int RtspPort { get; init; } = ReceiverDefaults.DefaultRtspPort;

    public string? InterfaceAddress { get; init; }

    public string ConfigDirectory { get; init; } = WindowsReceiverSettingsStore.GetDefaultConfigDirectory();

    public string? RaopKeyFile { get; init; }

    public bool DevelopmentRaopKeyAutoDetect { get; init; } = true;

    [JsonIgnore]
    public string? AirPlayPassword { get; init; }

    public string? ProtectedAirPlayPassword { get; init; }

    public string? AudioOutputDeviceId { get; init; }

    public bool FollowDefaultAudioOutputDevice { get; init; } = true;

    public bool StartReceiverOnLaunch { get; init; } = true;

    public ReceiverOptions ToReceiverOptions()
    {
        return new ReceiverOptions
        {
            ReceiverName = string.IsNullOrWhiteSpace(ReceiverName) ? ReceiverDefaults.DefaultReceiverName : ReceiverName,
            RtspPort = RtspPort <= 0 ? ReceiverDefaults.DefaultRtspPort : RtspPort,
            InterfaceAddress = string.IsNullOrWhiteSpace(InterfaceAddress) ? null : InterfaceAddress,
            ConfigDirectory = string.IsNullOrWhiteSpace(ConfigDirectory)
                ? WindowsReceiverSettingsStore.GetDefaultConfigDirectory()
                : ConfigDirectory,
            RaopKeyFile = string.IsNullOrWhiteSpace(RaopKeyFile) ? null : RaopKeyFile,
            AirPlayPassword = string.IsNullOrWhiteSpace(AirPlayPassword) ? null : AirPlayPassword,
            AudioOutputDeviceId = FollowDefaultAudioOutputDevice || string.IsNullOrWhiteSpace(AudioOutputDeviceId)
                ? null
                : AudioOutputDeviceId,
            FollowDefaultAudioOutputDevice = FollowDefaultAudioOutputDevice || string.IsNullOrWhiteSpace(AudioOutputDeviceId)
        };
    }
}
