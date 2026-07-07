// SPDX-License-Identifier: GPL-3.0-or-later

using System.Net;
using WinAirReceiver.Audio;
using WinAirReceiver.Control;
using WinAirReceiver.Network;
using WinAirReceiver.Playback;

namespace WinAirReceiver.Windows;

internal sealed record ReceiverDiagnosticsSnapshot(
    DateTimeOffset CapturedAt,
    ReceiverHostState State,
    string? LastError,
    string? LogPath,
    IPAddress? LocalAddress,
    string SettingsPath,
    WindowsReceiverSettings Settings,
    IReadOnlyList<NetworkInterfaceCandidate> NetworkCandidates,
    string? NetworkError,
    IReadOnlyList<WasapiAudioDeviceInfo> AudioDevices,
    string? AudioDeviceError,
    NowPlayingState NowPlaying,
    DacpRemoteControlStatus RemoteControl);
