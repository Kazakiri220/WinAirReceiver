# Decisions

This file records the decisions made before implementation so the project does not drift into unrelated goals.

## Product Direction

- Build a Windows local AirPlay 1 / RAOP audio receiver.
- The receiver must appear in the iOS AirPlay audio picker.
- The browser is not the receiver. A web UI may be added later only as configuration or diagnostics.

## Non-Goals

- No AirPlay 2 in the initial product.
- No video playback or screen mirroring.
- No cloud relay, NAT traversal, or remote account system.
- No installer for the first public release.

## Architecture

- New repository: do not rewrite inside the legacy Shairport4w repository.
- Split the implementation into `WinAirReceiver.Core` and host applications.
- First host is a command-line PoC.
- Later host is a Windows tray application.

## Platform and Distribution

- C# / .NET 10 LTS.
- Windows-first.
- Release artifact is a self-contained single-file `win-x64` executable.
- User configuration and logs are selected on first launch in the formal app, defaulting to `%APPDATA%\WinAirReceiver`.

## Protocol Scope

- AirPlay 1 / RAOP audio only.
- IPv4 first.
- One active sender at a time.
- No password protection in PoC.
- 44.1 kHz / 16-bit / stereo RAOP transport path is the initial target. Test media can be MP3, AAC, Apple Music, Spotify, or any iOS-playable source.

## Dependency Strategy

- WASAPI: NAudio is acceptable for PoC.
- mDNS/DNS-SD: Makaretu.Dns.Multicast is acceptable for PoC, with replacement space reserved.
- Crypto: use .NET platform libraries where possible.
- RTSP/RTP/RAOP state machine: implement in this repository.
- ALAC: use a license-compatible, auditable path; avoid copying AirPlay receiver implementations.

## Source Hygiene

Allowed:

- Read public documentation, README files, issues, and protocol notes.
- Run existing receivers for behavioral baseline testing.
- Compare wire behavior using Wireshark.

Not allowed:

- Copy Shairport4w, ShairportQt, Shairport Sync, or other receiver implementation code.
- Copy UI resources from legacy projects.
- Directly port legacy C/C++ files.