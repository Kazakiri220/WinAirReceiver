// SPDX-License-Identifier: GPL-3.0-or-later

using WinAirReceiver.Http;

namespace WinAirReceiver.Configuration;

public sealed record ReceiverOptions
{
    public string ReceiverName { get; init; } = ReceiverDefaults.DefaultReceiverName;

    public int RtspPort { get; init; } = ReceiverDefaults.DefaultRtspPort;

    public string? InterfaceAddress { get; init; }

    public string? ConfigDirectory { get; init; }

    public string? RaopKeyFile { get; init; }

    public string? AirPlayPassword { get; init; }

    public string? AudioOutputDeviceId { get; init; }

    public bool FollowDefaultAudioOutputDevice { get; init; } = true;

    public bool ReplaceActiveSession { get; init; } = true;

    public bool LocalWebServiceEnabled { get; init; }

    public bool FileUploadEnabled { get; init; }

    public bool StatusPageEnabled { get; init; }

    public int HttpPort { get; init; } = ReceiverDefaults.DefaultHttpPort;

    public string? ReceiveFolder { get; init; }

    public long MaxUploadBytes { get; init; } = HttpServer.DefaultMaxUploadBytes;

    public int MaxConcurrentUploads { get; init; } = 3;

    public bool ShortcutPullEnabled { get; init; }

    public string? ShortcutPullKey { get; init; }
}
