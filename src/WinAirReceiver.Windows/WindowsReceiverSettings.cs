// SPDX-License-Identifier: GPL-3.0-or-later

using System.Text.Json.Serialization;
using WinAirReceiver.Configuration;
using WinAirReceiver.Http;
using WinAirReceiver.Windows.FileReceive;

namespace WinAirReceiver.Windows;

internal sealed record WindowsReceiverSettings
{
    public int SettingsVersion { get; init; } = WindowsReceiverSettingsStore.CurrentSettingsVersion;

    public string ReceiverName { get; init; } = ReceiverDefaults.DefaultReceiverName;

    public int RtspPort { get; init; } = ReceiverDefaults.DefaultRtspPort;

    public string? InterfaceAddress { get; init; }

    public string ConfigDirectory { get; init; } = WindowsReceiverSettingsStore.GetDefaultConfigDirectory();

    public string? RaopKeyFile { get; init; }

    [JsonIgnore]
    public string? AirPlayPassword { get; init; }

    public string? ProtectedAirPlayPassword { get; init; }

    public string? AudioOutputDeviceId { get; init; }

    public string? AudioOutputDeviceName { get; init; }

    public bool FollowDefaultAudioOutputDevice { get; init; } = true;

    public int LocalVolumePercent { get; init; } = 100;

    public bool LocalMuted { get; init; }

    public bool StartReceiverOnLaunch { get; init; } = true;

    public string UiLanguage { get; init; } = "auto";

    public string UiTheme { get; init; } = "auto";

    public bool LocalWebServiceEnabled { get; init; }

    public bool FileUploadEnabled { get; init; }

    public bool ShortcutPullEnabled { get; init; }

    [JsonIgnore]
    public string? ShortcutPullKey { get; init; }

    public string? ProtectedShortcutPullKey { get; init; }

    public bool StatusPageEnabled { get; init; }

    public bool NotificationFaultEnabled { get; init; } = true;

    public bool NotificationUnexpectedDisconnectEnabled { get; init; } = true;

    public bool NotificationSenderConnectedEnabled { get; init; }

    public int HttpPort { get; init; } = ReceiverDefaults.DefaultHttpPort;

    public string ReceiveFolder { get; init; } = WindowsKnownFolders.GetDefaultReceiveFolder();

    public long MaxUploadBytes { get; init; } = HttpServer.DefaultMaxUploadBytes;

    public int MaxConcurrentUploads { get; init; } = ReceiveFolderUploadHandler.DefaultMaxConcurrentUploads;

    public bool MqttEnabled { get; init; }

    public string? MqttBrokerHost { get; init; }

    public int MqttBrokerPort { get; init; } = 1883;

    public string? MqttUsername { get; init; }

    [JsonIgnore]
    public string? MqttPassword { get; init; }

    public string? ProtectedMqttPassword { get; init; }

    public string MqttTopicPrefix { get; init; } = "winaireceiver";

    [JsonIgnore]
    public IReadOnlyList<string> ValidationWarnings { get; init; } = Array.Empty<string>();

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
            FollowDefaultAudioOutputDevice = FollowDefaultAudioOutputDevice || string.IsNullOrWhiteSpace(AudioOutputDeviceId),
            LocalWebServiceEnabled = LocalWebServiceEnabled,
            FileUploadEnabled = FileUploadEnabled,
            StatusPageEnabled = StatusPageEnabled,
            HttpPort = HttpPort is <= 0 or > 65535 ? ReceiverDefaults.DefaultHttpPort : HttpPort,
            ReceiveFolder = string.IsNullOrWhiteSpace(ReceiveFolder)
                ? WindowsKnownFolders.GetDefaultReceiveFolder()
                : ReceiveFolder,
            MaxUploadBytes = MaxUploadBytes <= 0 ? HttpServer.DefaultMaxUploadBytes : Math.Min(MaxUploadBytes, HttpServer.MaxUploadBytesCeiling),
            MaxConcurrentUploads = MaxConcurrentUploads <= 0
                ? ReceiveFolderUploadHandler.DefaultMaxConcurrentUploads
                : Math.Min(MaxConcurrentUploads, ReceiveFolderUploadHandler.MaxConcurrentUploadsCeiling),
            ShortcutPullEnabled = ShortcutPullEnabled,
            ShortcutPullKey = string.IsNullOrWhiteSpace(ShortcutPullKey) ? null : ShortcutPullKey
        };
    }
}
