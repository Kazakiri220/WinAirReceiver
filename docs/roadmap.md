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

- [x] Diagnostics view and log export.
- [x] Basic network/firewall troubleshooting hints.
- [x] Manual tray-host iPhone lifecycle validation.

### P1-W4: Release Packaging

- [x] Self-contained single-file release exe.
- [x] Release smoke test from the published executable path.

## P2: Playback Experience

### P2-W1: Now Playing Foundation

- [x] RTSP `SET_PARAMETER` preserves binary payloads for DMAP metadata and artwork.
- [x] Track title, artist, and album metadata are parsed from DMAP payloads.
- [x] Artwork payloads are retained for UI display without logging image bytes.
- [x] Duration and current position are parsed from AirPlay text parameters.
- [x] Volume and mute state are parsed and applied to playback gain.
- [x] Windows diagnostics show Now Playing text state and artwork preview.
- [x] Manual iPhone validation confirms metadata, artwork, progress, and volume/mute behavior with real media.

### P2-W2: Now Playing Polish

- [x] Tray tooltip/menu exposes concise current track state.
- [x] Diagnostics export includes enough Now Playing evidence to troubleshoot metadata issues.
- [x] Track-change behavior is validated across at least three songs.
- [x] Now Playing display remains responsive during track changes and rapid volume updates.
- [x] Missing/unsupported metadata payloads produce useful diagnostics without user-facing crashes.
- [x] Retained AirPlay volume is reapplied across pause/resume, flush, track-change, and reconnect playback windows.
- [x] Non-playback RTSP probe connections do not reset or replace an active RTP playback session.

## P3: Control and Security

- [x] DACP remote control: play/pause, previous, next.
- [x] Optional AirPlay password.
- [x] Authorization and password log redaction.
- [x] Configuration reset and migration.

## P4: Network Compatibility

- [x] mDNS IPv6/AAAA protocol groundwork.
- [x] mDNS IPv6 runtime socket selection groundwork.
- [x] App-level IPv6 interface selection and RTSP binding.
- [x] More complete multi-interface behavior.
- [x] Network-change recovery with active-playback restart suppression.
- [x] Replace temporary mDNS dependency with a focused implementation if needed.

## P5: Release Hardening

- [x] Release candidate verification script for tests, build, publish, smoke, diagnostics zip, and whitespace checks.
- [x] Fresh-machine release smoke on a Windows host without repository-local `.secrets`.
- [x] Manual published-exe iPhone playback regression pass.
- [x] Final user-facing release notes and known-issues review.
