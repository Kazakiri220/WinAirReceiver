# Release Notes

## Current Release Candidate

This release candidate is a Windows AirPlay 1 / RAOP audio receiver focused on local-network iPhone/iPad audio playback.

Validated release path:

- `win-x64` self-contained single-file `WinAirReceiver.Windows.exe`.
- Automated release verification with Core smoke tests, solution build, publish, published-exe smoke, diagnostics zip checks, release file-shape checks, and `git diff --check`.
- Fresh-machine-style smoke from an isolated `%TEMP%` stage without repository-local `.secrets`.
- Published-exe iPhone playback regression on the default IPv4 path.

Latest P5 validation evidence:

- P5-W1 release verification: PASS.
- P5-W2 fresh-machine-style smoke: PASS, with `raopKeyConfigured=False` and `requireNoRaopKeySatisfied=True`.
- P5-W3 published-exe iPhone playback regression: PASS.

## Included

- Windows tray receiver host.
- AirPlay 1 / RAOP audio discovery, handshake, RTP reception, AES decrypt, ALAC decode, and WASAPI playback.
- Receiver name and output device settings.
- Follow-default-output-device behavior.
- Now Playing metadata, artwork, progress, volume, and mute handling.
- DACP remote control commands when a compatible sender advertises DACP.
- Optional AirPlay password.
- Settings migration/reset with DPAPI-protected AirPlay password storage.
- Diagnostics view and diagnostics zip export with redacted settings/logs.
- Multi-IPv4 advertisement and session-local address handling.
- Conservative tray-host network-change recovery.

## Known Issues And Boundaries

- AirPlay 2 is not supported.
- Video, screen mirroring, DRM playback, web receiver mode, cloud relay, NAT traversal, and remote accounts are not supported.
- Default discovery/playback is IPv4. IPv6 support is groundwork only and remains explicit opt-in until real iOS IPv6 validation is completed.
- The current test environment cannot validate iPhone IPv6 playback because the active WLAN adapter has no link-local IPv6 address; only virtual adapters have IPv6.
- Current development/test playback requires configuring compatible local RAOP key material. Fresh-machine smoke verifies that repository-local `.secrets` material is not automatically used outside the development tree.
- One active sender is supported at a time. A new playback session replaces the previous active session.
- DACP remote controls depend on the sender advertising a matching `_dacp._tcp.local.` service while the AirPlay route is active.
- Windows Firewall, router multicast filtering, or blocked UDP 5353 can prevent discovery.
- Wi-Fi/network transitions can still interrupt active playback. The receiver avoids unnecessary restarts during recent RTP activity and restarts discovery/listeners after network changes, but iOS owns the AirPlay 1 RTSP/RTP sender session and may need to reconnect after a real network break.
- Physical output-device unplug/replug recovery has supporting code, but exhaustive hardware stress testing remains a release-validation risk.

## Useful Commands

Release verification:

```cmd
cmd /c scripts\p5w1-release-verify.cmd -NoRestore
```

Fresh-machine-style smoke:

```cmd
cmd /c scripts\p5w2-fresh-machine-smoke.cmd -NoRestore
```

Published-exe iPhone playback regression prepare:

```cmd
cmd /c scripts\p5w3-iphone-playback-regression.cmd -NoRestore -PrepareOnly
```
