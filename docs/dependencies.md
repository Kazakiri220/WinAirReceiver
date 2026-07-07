# Dependencies

This file records intended third-party dependency use and the current dependency boundary.

## Current Rule

Do not add AirPlay receiver implementation libraries. RTSP, RTP, session state, and RAOP-specific behavior are implemented in this repository.

## Current Implementation

- mDNS/DNS-SD uses the focused in-repository implementation under `src\WinAirReceiver.Core\Mdns`.
- No external mDNS/DNS-SD NuGet package is referenced by the Core, PoC, Windows host, or Core smoke test projects.
- The in-repo mDNS scope is intentionally narrow: RAOP service advertisement, A/AAAA records, DNS name compression parsing, and DACP endpoint query parsing needed by AirPlay 1 audio.

## PoC Candidates

| Area | Candidate | License | Use | Replacement Risk |
| --- | --- | --- | --- | --- |
| WASAPI | NAudio | MIT | Windows shared-mode playback and device enumeration. | Low for PoC; keep audio output behind an interface. |
| mDNS/DNS-SD | Focused in-repo implementation | GPL-3.0-or-later | RAOP advertisement plus DACP query parsing required by this receiver. | Low for current scope; broaden only with targeted tests and real-device validation. |
| Logging | Microsoft.Extensions.Logging or simple JSONL writer | MIT | Structured diagnostics. | Low. |
| Crypto | .NET platform crypto | MIT/.NET | AES/RSA primitives. | Low. |
| ALAC | Apple ALAC reference or compatible bridge | Apache-2.0 or compatible | Decode RAOP audio payloads to PCM. | Medium; keep decoder behind an interface. |

## Dependency Boundaries

- Dependencies must be compatible with GPL-3.0-or-later redistribution.
- Private key material, session keys, passwords, and Authorization headers must not be logged.
- Any dependency with unclear provenance is rejected until reviewed.
