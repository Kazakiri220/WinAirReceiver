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
- mDNS/DNS-SD: use the focused in-repository implementation for RAOP advertisement and DACP query parsing; do not add an external mDNS package unless a future protocol requirement justifies it.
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

## Post-0.1.0 Direction (2026-07)

- Embed the well-known AirPort Express RAOP key as the built-in default, keeping the external key-file override. Accepted as an explicit maintainer decision after security/legal risk review; document key provenance in README/NOTICE. Prioritized as a 0.1.1 fast-follow (biggest usability win, independent of the 0.2 HTTP framework) — see roadmap P6.
- AirPlay video / screen mirroring stays out of the roadmap: the FairPlay handshake carries the deepest legal gray zone and the highest iOS-update maintenance tax in the AirPlay surface.
- Native AirDrop stays out: Windows has no AWDL support. The underlying need is served by a LAN file-receive endpoint instead.
- AirPlay 2 audio is deferred with explicit re-entry triggers recorded in the roadmap, not abandoned. It is strategic insurance against an AirPlay 1 fallback sunset, taken out only when a sunset signal appears.
- Expansion focus, in priority order: LAN file receive and discovery self-diagnosis (P6), native Windows integration (P7), AirPlay sender (P8).

## Bidirectional LAN File Exchange Priority (2026-07-23)

- The maintainer's immediate need is file **send and receive**, so P9 bidirectional LAN file
  exchange moves ahead of the remaining P8.3 shairport-sync/hardware/drift qualification. P8's
  implemented preview foundation, numbering, and unresolved external-validation record remain
  intact and resume after P9 or when the required target becomes available.
- P9 extends the implemented P6 HTTP/multipart receive foundation. Phone/browser/Shortcut → PC keeps
  the existing bounded upload path; PC → phone/browser/another PC uses ordinary LAN HTTP downloads
  for files explicitly selected in the Windows UI.
- This remains a substitute for the user's underlying AirDrop workflow, not native AirDrop/AWDL.
  No directory browsing, remote filesystem paths, cloud relay, NAT traversal, permanent links,
  accounts, or public-Internet exposure enter scope.
- One process owns one temporary exchange session. Direct access uses a high-entropy in-memory bearer
  URL; manual entry uses a shorter rate-limited join code. Stop, replacement, expiry, reset, and
  process exit close new access. Tokens, codes, selected paths, and file lists are never persisted.
- Temporary token-authorized browser upload and permanent unauthenticated Shortcut `/upload` are
  independent consent gates. Starting an exchange may enable the local HTTP listener but must not
  turn on permanent upload.
- URL plus join code is the required usable flow. A locally generated QR is valuable polish but may
  not block the first qualified release and may not use a package, CDN, or online QR service.
- P9 is the 0.4 release-driving milestone; the AirPlay sender can remain labeled experimental
  preview in that release until its external-target qualification is complete.
- AirPlay 2 audio remains under evaluation with its existing re-entry triggers; the P9 priority does
  not change its cost/benefit decision.
