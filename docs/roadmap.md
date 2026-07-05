# Roadmap

## P0: Proof of Concept Survival Line

- [ ] ShairportQt baseline test passes on the target network.
- [x] iPhone can discover WinAirReceiver.
- [x] RTSP/RAOP handshake succeeds.
- [x] RTP packets are received.
- [x] AES and ALAC pipeline produces PCM buffers.
- [x] WASAPI plays to the default Windows output device.
- [x] Playback remains stable for 10 minutes.
- [x] Pause, resume, disconnect, and reconnect each pass at least three times.
- [x] JSONL logs identify the failing stage when something breaks.

## P1: First Usable Release

### P1-W1: Tray Host and App Data Foundation

- [x] Tray application shell.
- [x] First-run configuration/log directory selection, default `%APPDATA%\WinAirReceiver`.
- [x] Start/stop receiver action.
- [x] Persist basic Windows host settings in `%APPDATA%\WinAirReceiver\settings.json`.
- [x] Select a local RAOP key file without logging key material.

### P1-W2: User Settings and Output Device Control

- [x] Receiver name setting.
- [x] Output device selection.
- [x] Follow default output device.
- [x] Device disconnect/reconnect handling.

### P1-W3: Diagnostics and Troubleshooting

- [ ] Diagnostics view and log export.
- [ ] Basic network/firewall troubleshooting hints.
- [ ] Manual tray-host iPhone lifecycle validation.

### P1-W4: Release Packaging

- [ ] Self-contained single-file release exe.
- [ ] Release smoke test from the published executable path.

## P2: Playback Experience

- Track title, artist, album metadata.
- Artwork display.
- Duration and current position.
- Volume sync and mute state.

## P3: Control and Security

- DACP remote control: play/pause, previous, next.
- Optional AirPlay password.
- Authorization and password log redaction.
- Configuration reset and migration.

## P4: Network Compatibility

- IPv6.
- More complete multi-interface behavior.
- Network-change recovery.
- Replace temporary mDNS dependency with a focused implementation if needed.
