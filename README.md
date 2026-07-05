# WinAirReceiver

WinAirReceiver is a Windows local-network AirPlay 1 / RAOP audio receiver. The goal is to let iOS devices stream audio to a Windows PC through the system AirPlay picker.

Status: PoC protocol and audio diagnostics through Week 3 are complete. Discovery, RTSP/RAOP handshake, RTP UDP reception, RAOP AES decrypt, ALAC frame diagnostics, and ALAC-to-PCM buffer reconstruction are implemented and manually verified with live iPhone traffic. WASAPI shared-mode playback is the next milestone.

## Scope

In scope for the first proof of concept:

- AirPlay 1 / RAOP audio receiver on Windows.
- IPv4 mDNS/DNS-SD service advertisement for `_raop._tcp.local`.
- RTSP/RAOP session handshake.
- RTP audio packet receive path.
- AES/ALAC decode path.
- WASAPI shared-mode playback.
- Structured JSONL diagnostics.
- One active sender at a time; a new sender replaces the current session.

Out of scope for the first proof of concept:

- AirPlay 2.
- Video, screen mirroring, or DRM playback.
- Web receiver mode.
- Cloud relay, NAT traversal, or remote accounts.
- Metadata, artwork, DACP remote control, password protection, and IPv6.

## Technology

- Language: C#.
- Target framework: .NET 10 LTS.
- Initial distribution goal: `win-x64` self-contained single-file executable.
- Core architecture: protocol core library plus host applications.

## Repository Layout

```text
src/
  WinAirReceiver.Core/      Protocol, session, config, logging contracts.
  WinAirReceiver.Poc/       Command-line proof-of-concept host.
  WinAirReceiver.Windows/   Future tray application host.

tests/
  WinAirReceiver.Core.Tests/

docs/
  decisions.md
  roadmap.md
  poc-test-plan.md
  legal-notes.md
  build.md
```

## Build

This repository targets .NET 10. With the local SDK installed, run:

```powershell
.\.dotnet\dotnet.exe build .\WinAirReceiver.sln
.\.dotnet\dotnet.exe run --project .\tests\WinAirReceiver.Core.Tests\WinAirReceiver.Core.Tests.csproj
```

## License

GPL-3.0-or-later. See `LICENSE` and `docs/legal-notes.md`.
