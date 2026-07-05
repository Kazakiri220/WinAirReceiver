# Roadmap

## P0: Proof of Concept Survival Line

- [ ] ShairportQt baseline test passes on the target network.
- [x] iPhone can discover WinAirReceiver.
- [x] RTSP/RAOP handshake succeeds.
- [x] RTP packets are received.
- [x] AES and ALAC pipeline produces PCM buffers.
- [ ] WASAPI plays to the default Windows output device.
- [ ] Playback remains stable for 10 minutes.
- [ ] Pause, resume, disconnect, and reconnect each pass at least three times.
- [x] JSONL logs identify the failing stage when something breaks.

## P1: First Usable Release

- Tray application.
- First-run configuration/log directory selection, default `%APPDATA%\WinAirReceiver`.
- Receiver name setting.
- Output device selection.
- Follow default output device.
- Device disconnect/reconnect handling.
- Start/stop receiver action.
- Diagnostics view and log export.
- Basic network/firewall troubleshooting hints.
- Self-contained single-file release exe.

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
