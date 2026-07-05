// SPDX-License-Identifier: GPL-3.0-or-later

using WinAirReceiver.Configuration;

namespace WinAirReceiver.Windows;

internal sealed record WindowsReceiverSettings
{
    public string ReceiverName { get; init; } = ReceiverDefaults.DefaultReceiverName;

    public int RtspPort { get; init; } = ReceiverDefaults.DefaultRtspPort;

    public string? InterfaceAddress { get; init; }

    public string ConfigDirectory { get; init; } = WindowsReceiverSettingsStore.GetDefaultConfigDirectory();

    public string? RaopKeyFile { get; init; }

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
            AudioOutputDeviceId = FollowDefaultAudioOutputDevice || string.IsNullOrWhiteSpace(AudioOutputDeviceId)
                ? null
                : AudioOutputDeviceId,
            FollowDefaultAudioOutputDevice = FollowDefaultAudioOutputDevice || string.IsNullOrWhiteSpace(AudioOutputDeviceId)
        };
    }
}
