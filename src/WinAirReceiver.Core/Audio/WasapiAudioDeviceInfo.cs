// SPDX-License-Identifier: GPL-3.0-or-later

namespace WinAirReceiver.Audio;

public sealed record WasapiAudioDeviceInfo(
    string Id,
    string Name,
    bool IsDefault);
