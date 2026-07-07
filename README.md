# WinAirReceiver

WinAirReceiver is a Windows local-network AirPlay 1 / RAOP audio receiver. It lets iPhone and iPad devices stream audio to a Windows PC through the system AirPlay audio picker.

Current status: release-candidate hardening is complete through automated release verification, fresh-machine-style smoke, and a published-executable iPhone playback regression pass on the validated IPv4 path.

## Features

- Windows tray host with start/stop controls.
- AirPlay 1 / RAOP audio receiving over the local network.
- IPv4 mDNS/DNS-SD advertisement for `_raop._tcp.local`.
- RTSP/RAOP handshake, RTP audio reception, AES decrypt, ALAC decode, and WASAPI shared-mode playback.
- Receiver name, output device selection, and follow-default-output-device settings.
- Now Playing metadata, artwork, progress, volume, and mute handling.
- DACP remote control commands for play/pause, previous, and next when the sender advertises a DACP endpoint.
- Optional AirPlay password with redacted authentication diagnostics.
- Diagnostics view and diagnostics zip export with redacted settings and logs.
- Network-change recovery in the Windows tray host.
- Self-contained single-file `win-x64` release executable.

## Current Boundaries

- AirPlay 1 / RAOP audio only.
- No AirPlay 2, video playback, screen mirroring, DRM playback, web receiver mode, cloud relay, NAT traversal, or remote accounts.
- The default discovery and playback path is IPv4. IPv6 support is implemented as groundwork and explicit opt-in only; it is not enabled by default.
- One active sender is supported at a time.
- Current development/test playback requires a compatible local RAOP key file to be configured. The fresh-machine smoke path intentionally verifies that repository-local `.secrets` material is not picked up outside the development tree.

See [docs/release-notes.md](docs/release-notes.md) for release notes and known issues.

## Build And Verify

This repository targets .NET 10. With the local SDK installed:

```cmd
cmd /c .\.dotnet\dotnet.exe run --project .\tests\WinAirReceiver.Core.Tests\WinAirReceiver.Core.Tests.csproj
cmd /c scripts\p5w1-release-verify.cmd -NoRestore
```

Fresh-machine-style release smoke:

```cmd
cmd /c scripts\p5w2-fresh-machine-smoke.cmd -NoRestore
```

Published-exe iPhone playback regression harness:

```cmd
cmd /c scripts\p5w3-iphone-playback-regression.cmd -NoRestore -PrepareOnly
```

## Repository Layout

```text
src/
  WinAirReceiver.Core/      Protocol, audio, networking, diagnostics, playback, and control core.
  WinAirReceiver.Poc/       Command-line proof-of-concept host.
  WinAirReceiver.Windows/   Windows tray host.

tests/
  WinAirReceiver.Core.Tests/

docs/
  roadmap.md
  build.md
  release-notes.md
  legal-notes.md
```

## License

GPL-3.0-or-later. See [LICENSE](LICENSE) and [docs/legal-notes.md](docs/legal-notes.md).
